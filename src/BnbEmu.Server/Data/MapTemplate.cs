using System;
using System.Collections.Generic;
using System.Text;
using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Data;

// ============================================================================
// Map/*.bin —— 单张地图的元数据（真端 CGameMapTmpl）
// ============================================================================
//
// 文件头是紧挨着的 little-endian int32 序列，没有魔数也没有长度前缀；
// v < 1000 的老格式没有 maxTeam/old/arg40 三个字段，直接用常量补（真端同样这么干）。
// 全部 173 张现役地图都是 v=1000，老格式分支只为兼容留档。
// ============================================================================

// Map/ 下的 .bin 头字段，顺序与真端 CGameMapTmpl::LoadMap 的读取顺序一一对应。
// 括号里的偏移是 v1000 格式的文件内字节偏移，便于对着 hex 看。
public sealed record MapHeader(
    int Version,           // +0
    int MaxTeam,           // +4   队伍/颜色组数（1=单人图 / 2 / 3 / 4 / 8=混战）
    int Old,               // +8
    int Width,             // +12  171 张图恒为 15
    int Height,            // +16  171 张图恒为 13
    int MaxPlayer,         // +20  房间总人数上限（实测只有 1 / 4 / 6 / 8）
    int LevelLimit,        // +24  进图等级门槛（500 = 常规玩法够不到的锁图）
    int PremiumOnly,       // +28  1 = 会员专属
    int GhostStart,        // +32
    int GhostFreq,         // +36
    int Arg68,             // +40
    // --- 飞机空投时间轴（S→C op 175 的前两个 dword，客户端 CGameStage+0x30FC / +0x3108）---
    // 单位混用是地图数据本来的样子：600 张图写 60000/22000（毫秒），几十张写 30/30（秒）——
    // 客户端 S2C_Op175_SetDynamicItemTable 见到 <1000 的值会 ×1000 统一成毫秒。原值直传即可。
    // 两个值只要有一个是 0，客户端 sub_551626 就直接 return（64 张图是 0/0，本来就没有飞机）。
    int AirplaneFirstDrop, // +44  首次投弹时刻
    int AirplaneInterval,  // +48  投弹间隔
    int MissionType,       // +52  > 0 即任务图
    int LapTileCount,      // +56
    int LapTime,           // +60
    int LapBonus,          // +64
    int SyncGameObjCount)  // +68
{
    // 本局可用的出生点数量：真端 LaunchGameStage 的 min(maxPlayer, MAX_SESSION_SLOTS)。
    public int SpawnCount => Math.Clamp(MaxPlayer, 1, DomainConstants.MaxSessionSlots);
}

// 棋盘格坐标（显式区分行/列，避免 (row, col) 与 (col, row) 写反）。
public sealed record MapCell(int Row, int Col)
{
    // 对应 CA.exe CBomber 格对齐像素坐标 (40 * col, 40 * row + 39)。
    public (int X, int Y) ToBomberPixel() => (Col * CellPixelSize, Row * CellPixelSize + CellPixelSize - 1);

    private const int CellPixelSize = 40;
}

// 地图开局静态单格语义（由地图 .bin + ObjectTable + TileInfoList 联合解析）。
public sealed record InitialCellTile(
    TileKind Kind = TileKind.Empty,
    int Durability = 0,
    int BlockTileId = -1,
    bool IsPinTile = false)
{
    public bool Walkable => Kind.Walkable();
    public bool Destructible => Kind.Destructible();
    public bool BlocksFlame => Kind.BlocksFlame();

    public static InitialCellTile Empty { get; } =
        new(Kind: TileKind.Empty, Durability: 0, BlockTileId: -1, IsPinTile: false);
}

// 地图 .bin 尾部单图道具权重覆盖条目（对应 CA.exe sub_65F184 第一段）。
public sealed record MapItemWeightOverride(
    string ItemName,
    int Count);

// 地图 .bin 尾部定点道具条目（对应 CA.exe sub_65F184 第二段 CFixedItemAttr）。
// Probability = 触发概率 0..100（100 为必定生成，1..99 消耗一次 LCG 判定）。
public sealed record MapFixedItemSpawn(
    string ItemName,
    int Row,
    int Col,
    int Probability);

// 地图 .bin 尾部道具生成配置。
// ItemSpawnProb = 全局道具掉落权重倍率百分比（对应 CA.exe CItemMan+157204；如 100 / 60 / 70 / 150）。
public sealed record MapItemTable(
    int ItemSpawnProb = 100,
    IReadOnlyList<MapItemWeightOverride>? WeightOverrides = null,
    IReadOnlyList<MapFixedItemSpawn>? FixedItems = null)
{
    public IReadOnlyList<MapItemWeightOverride> WeightOverrides { get; init; } =
        WeightOverrides ?? Array.Empty<MapItemWeightOverride>();

    public IReadOnlyList<MapFixedItemSpawn> FixedItems { get; init; } =
        FixedItems ?? Array.Empty<MapFixedItemSpawn>();
}

// 一张地图的完整模板：文件名 + 头字段 + 出生点与初始地形格网。
//
// Name 是不带前缀和扩展名的图名（"Bula00"），与 resource/fx/Map/Bula00.bin、
// 以及 fxdynmapinfo.json 里的 name 字段完全同形。
// ThemeName 为 null 表示 "Map/_xxx" 这类无主题图。
// HasMapScriptBombs = 该图 .bin 尾部的 <mapscript> 里是否含 <bomb .../> 动作
// （地图脚本炮台 / 金银岛炮台）。只有含它的地图才会在局内由客户端发 C→S op 133
// 上报炮击格子；服务端据此在开局 op 100 里给 0 号槽补「地图脚本控制权」
// （bit1，见 SetPlayer 的 mapScriptController）。扫描的是 <mapscript> 里的 <bomb> 节点，
// 30 张图命中（PangLand00~16 / Clover01~06 / SnowyFields15~16 / Monster19~21,36 / MonSeal99）。
// MonsterStage = 怪物模式（StageClear / Mode 14）关卡脚本元数据，直接从 .bin 尾部
// <StageClearScript> XML 解析；非怪物图为 null。
// Spawns = 地图内各出生点编号 0 until maxPlayer 对应的棋盘格 (row, col)。
// InitialTiles = 行主序 width * height 精细地形表；已展开多格静态建筑并识别可穿行躲藏块（如草丛）。
// ItemTable = 地图 .bin 尾部的道具生成权重覆盖、全局倍率与定点道具配置。
public sealed record MapTemplate(
    string Name,
    string? ThemeName,
    MapHeader Header,
    bool HasMapScriptBombs = false,
    MonsterStageSpec? MonsterStage = null,
    IReadOnlyList<MapCell>? Spawns = null,
    IReadOnlyList<InitialCellTile>? InitialTiles = null,
    MapItemTable? ItemTable = null)
{
    // 低于此版本的地图走老格式（maxTeam 固定 MAX_SESSION_SLOTS）。
    private const int MapVersionMin = 1000;
    private const int MinBoardSize = 1;
    private const int MaxBoardSize = 64;
    private const int MaxTrailingEntries = 1000;

    public IReadOnlyList<MapCell> Spawns { get; init; } = Spawns ?? Array.Empty<MapCell>();

    public IReadOnlyList<InitialCellTile> InitialTiles { get; init; } =
        InitialTiles ?? Array.Empty<InitialCellTile>();

    public MapItemTable ItemTable { get; init; } = ItemTable ?? new MapItemTable();

    // 真端数据包里的条目名（无扩展名）："Map/Bula00"。
    public string Entry => $"Map/{Name}";

    public int MaxPlayer => Header.SpawnCount;
    public int MaxTeam => Header.MaxTeam;
    public int LevelLimit => Header.LevelLimit;
    public bool PremiumOnly => Header.PremiumOnly == 1;
    public bool IsMissionMap => Header.MissionType > 0;

    // 棋盘列数 (宽)。743/746 张图恒为 15，个别奖励图更大。
    public int Width => Math.Clamp(Header.Width, MinBoardSize, MaxBoardSize);

    // 棋盘行数 (高)。743/746 张图恒为 13。
    public int Height => Math.Clamp(Header.Height, MinBoardSize, MaxBoardSize);

    // 格子是否落在本图棋盘内（注意参数顺序: 先列后行, 与协议 (row, col) 相反）。
    public bool ContainsCell(int col, int row) =>
        col >= 0 && col < Width && row >= 0 && row < Height;

    // 按出生点编号取棋盘格（越界返回 null）。
    public MapCell? SpawnCell(int spawnIndex) =>
        spawnIndex >= 0 && spawnIndex < Spawns.Count ? Spawns[spawnIndex] : null;

    // 按出生点编号取 CA.exe 格对齐像素坐标 (40 * col, 40 * row + 39)。
    public (int X, int Y)? SpawnPixel(int spawnIndex) => SpawnCell(spawnIndex)?.ToBomberPixel();

    // 查询指定格的开局静态地形（越界返回不可破坏墙）。
    public InitialCellTile InitialTileAt(int row, int col)
    {
        if (!ContainsCell(col, row))
        {
            return new InitialCellTile(TileKind.Wall);
        }

        var index = row * Width + col;
        return index >= 0 && index < InitialTiles.Count ? InitialTiles[index] : InitialCellTile.Empty;
    }

    // 该格开局时是否不可通行（墙体 / 普通箱 / 可推箱；草丛等 TileKind.PassableHide 返回 false）。
    public bool IsInitiallyBlocked(int row, int col) => !InitialTileAt(row, col).Walkable;

    // 复制一份精细初始地形数组（行主序 row * width + col），供 Game.Sim 的 SimBoard 初始化。
    public InitialCellTile[] CopyInitialTileGrid()
    {
        var total = Width * Height;
        if (InitialTiles.Count != total)
        {
            var empty = new InitialCellTile[total];
            Array.Fill(empty, InitialCellTile.Empty);
            return empty;
        }

        var copy = new InitialCellTile[total];
        for (var i = 0; i < total; i++)
        {
            copy[i] = InitialTiles[i];
        }

        return copy;
    }

    // 与真端 GetRandomMapIdx 相同的初筛条件：人数与队伍数都得装得下。
    public bool CanHost(int players, int teams) =>
        players >= 1 && players <= MaxPlayer && teams <= MaxTeam;

    // 与真端 CGameMapTmplList::CheckGetThemeIdx 一致：去掉末尾两位编号
    // （"Cemetery01" → "Theme/Cemetery"）；"Map/_xxx" 没有主题。
    public static string? ThemeNameOf(string name) =>
        name.StartsWith('_') ? null : "Theme/" + name[..^2];

    // 解析一个 Map/ 下的 .bin。数据损坏时抛异常，由调用方补上文件名上下文。
    // tileInfoResolver 缺省走 TileInfoCatalog.OfObjectId（会触发 ObjectTable/TileInfoList 惰性加载）。
    public static MapTemplate Parse(
        string name,
        byte[] data,
        Func<int, TileInfoSpec?>? tileInfoResolver = null)
    {
        tileInfoResolver ??= TileInfoCatalog.OfObjectId;
        var reader = new MapBinReader(data);
        var version = reader.ReadInt32();
        int maxTeam;
        int old;
        int width;
        if (version < MapVersionMin)
        {
            maxTeam = DomainConstants.MaxSessionSlots;
            old = 1;
            width = version;
        }
        else
        {
            maxTeam = reader.ReadInt32();
            old = reader.ReadInt32();
            width = reader.ReadInt32();
        }

        // 两种格式都先吃掉 +44 再读 +48 的人数（真端 0040C2B5 同一段代码）。
        var height = reader.ReadInt32();
        var header = new MapHeader(
            Version: version,
            MaxTeam: maxTeam,
            Old: old,
            Width: width,
            Height: height,
            MaxPlayer: reader.ReadInt32(),
            LevelLimit: reader.ReadInt32(),
            PremiumOnly: reader.ReadInt32(),
            GhostStart: reader.ReadInt32(),
            GhostFreq: reader.ReadInt32(),
            Arg68: reader.ReadInt32(),
            AirplaneFirstDrop: reader.ReadInt32(),
            AirplaneInterval: reader.ReadInt32(),
            MissionType: reader.ReadInt32(),
            LapTileCount: reader.ReadInt32(),
            LapTime: reader.ReadInt32(),
            LapBonus: reader.ReadInt32(),
            SyncGameObjCount: reader.ReadInt32());
        var safeWidth = Math.Clamp(header.Width, MinBoardSize, MaxBoardSize);
        var safeHeight = Math.Clamp(header.Height, MinBoardSize, MaxBoardSize);
        var rawSpawnCount = Math.Max(header.MaxPlayer, 0);
        var spawns = new List<MapCell>();
        var tiles = new InitialCellTile[safeWidth * safeHeight];
        Array.Fill(tiles, InitialCellTile.Empty);
        var itemTable = new MapItemTable();

        // v1000 布局（746/746 地图实测通过）：
        //   +72: 1×int32 额外标志
        //   +76: maxPlayer × (int32 col, int32 row) 出生点表
        //   +76+maxPlayer*8: 1×int32 teleportLinkCount + N×16B
        //   其后: width*height × (int32 groundTileId, int32 blockTileId)，行主序 row*width+col
        // 长度比较用 long 防畸形头字段乘法溢出（原版 int 溢出后可能误判，属防护性收紧）。
        if (version >= MapVersionMin && reader.Remaining >= 4L + rawSpawnCount * 8L)
        {
            reader.ReadInt32(); // extra/flag
            for (var i = 0; i < rawSpawnCount; i++)
            {
                var col = reader.ReadInt32();
                var row = reader.ReadInt32();
                spawns.Add(new MapCell(Row: row, Col: col));
            }

            var tileBytes = safeWidth * safeHeight * 8;
            if (reader.Remaining >= 4)
            {
                var linkCount = Math.Max(reader.ReadInt32(), 0);
                if (linkCount > 0 && reader.Remaining >= linkCount * 16L)
                {
                    reader.ReadBytes(linkCount * 16);
                }

                if (reader.Remaining >= tileBytes)
                {
                    var rawGroundIds = new int[safeWidth * safeHeight];
                    var rawBlockIds = new int[safeWidth * safeHeight];
                    Array.Fill(rawGroundIds, -1);
                    Array.Fill(rawBlockIds, -1);
                    for (var row = 0; row < safeHeight; row++)
                    {
                        for (var col = 0; col < safeWidth; col++)
                        {
                            var cellIndex = row * safeWidth + col;
                            rawGroundIds[cellIndex] = reader.ReadInt32();
                            rawBlockIds[cellIndex] = reader.ReadInt32();
                        }
                    }

                    // 结合 ObjectTable + TileInfoList 解析精细地形：
                    // - type=1 多格静态建筑锚点在左下角 (row, col)，向 [row-(h-1)..row] × [col..col+w-1] 展开；
                    // - type=3 且四向进入位全 0 的实心变体（铁丝网）判为 BarbedWire（挡人不挡火）；
                    //   其余 type=3（Herb / Tent / IceHouse 等）标记为 PassableHide，可正常穿行。
                    for (var row = 0; row < safeHeight; row++)
                    {
                        for (var col = 0; col < safeWidth; col++)
                        {
                            var blockTileId = rawBlockIds[row * safeWidth + col];
                            if (blockTileId == -1)
                            {
                                continue;
                            }

                            var spec = tileInfoResolver(blockTileId);
                            if (spec is null)
                            {
                                tiles[row * safeWidth + col] = new InitialCellTile(
                                    Kind: TileKind.Wall,
                                    Durability: 0,
                                    BlockTileId: blockTileId);
                                continue;
                            }

                            if (spec.Kind == TileKind.Wall &&
                                (spec.WidthCells > 1 || spec.HeightCells > 1))
                            {
                                var minRow = Math.Max(row - spec.HeightCells + 1, 0);
                                var maxCol = Math.Min(col + spec.WidthCells - 1, safeWidth - 1);
                                var wallTile = new InitialCellTile(
                                    Kind: TileKind.Wall,
                                    Durability: 0,
                                    BlockTileId: blockTileId);
                                for (var expandedRow = minRow; expandedRow <= row; expandedRow++)
                                {
                                    for (var expandedCol = col; expandedCol <= maxCol; expandedCol++)
                                    {
                                        tiles[expandedRow * safeWidth + expandedCol] = wallTile;
                                    }
                                }
                            }
                            else
                            {
                                tiles[row * safeWidth + col] = new InitialCellTile(
                                    Kind: spec.Kind,
                                    Durability: spec.Kind.Destructible() ? spec.Durability : 0,
                                    BlockTileId: blockTileId);
                            }
                        }
                    }

                    // 叠加 ground 层固定钉子属性（与 block 层正交，如 Camp15 强力箱下埋设的 PinGround01）
                    for (var cellIndex = 0; cellIndex < safeWidth * safeHeight; cellIndex++)
                    {
                        var groundId = rawGroundIds[cellIndex];
                        if (groundId >= 0 && tileInfoResolver(groundId)?.IsPinTile == true)
                        {
                            tiles[cellIndex] = tiles[cellIndex] with { IsPinTile = true };
                        }
                    }

                    itemTable = ParseTrailingItemTable(reader);
                }
            }
        }

        return new MapTemplate(
            Name: name,
            ThemeName: ThemeNameOf(name),
            Header: header,
            HasMapScriptBombs: ContainsMapScriptBomb(data),
            MonsterStage: MonsterStageSpec.ParseFromMapBin(name, data),
            Spawns: spawns.AsReadOnly(),
            InitialTiles: Array.AsReadOnly(tiles),
            ItemTable: itemTable);
    }

    private static MapItemTable ParseTrailingItemTable(MapBinReader reader)
    {
        if (reader.Remaining < 4)
        {
            return new MapItemTable();
        }

        var overrideCount = reader.ReadInt32();
        if (overrideCount < 0 || overrideCount > MaxTrailingEntries)
        {
            return new MapItemTable();
        }

        var overrides = new List<MapItemWeightOverride>(overrideCount);
        for (var i = 0; i < overrideCount; i++)
        {
            if (reader.Remaining < 8)
            {
                return new MapItemTable();
            }

            var name = reader.ReadCString();
            if (name is null || reader.Remaining < 4)
            {
                return new MapItemTable();
            }

            var count = reader.ReadInt32();
            overrides.Add(new MapItemWeightOverride(ItemName: name, Count: count));
        }

        if (reader.Remaining < 8)
        {
            return new MapItemTable(WeightOverrides: overrides.AsReadOnly());
        }

        var itemSpawnProb = reader.ReadInt32();
        var fixedCount = reader.ReadInt32();
        if (fixedCount <= 0 || fixedCount > MaxTrailingEntries)
        {
            return new MapItemTable(
                ItemSpawnProb: itemSpawnProb,
                WeightOverrides: overrides.AsReadOnly());
        }

        var fixedItems = new List<MapFixedItemSpawn>(fixedCount);
        for (var i = 0; i < fixedCount; i++)
        {
            if (reader.Remaining < 4)
            {
                continue;
            }

            var name = reader.ReadCString();
            if (name is null || reader.Remaining < 3)
            {
                continue;
            }

            var col = reader.ReadByte();
            var row = reader.ReadByte();
            var probability = reader.ReadByte();
            fixedItems.Add(new MapFixedItemSpawn(
                ItemName: name, Row: row, Col: col, Probability: probability));
        }

        return new MapItemTable(
            ItemSpawnProb: itemSpawnProb,
            WeightOverrides: overrides.AsReadOnly(),
            FixedItems: fixedItems.AsReadOnly());
    }

    // 有没有 <mapscript> 里的 <bomb .../> 动作。
    //
    // 全文扫（地图 .bin 最大 ~140KB，载入时一次即可）：脚本段在文件末尾，但
    // <bomb> 节点可能散布得很开，只看尾部窗口会漏掉 PangLand11/12/16 这类长脚本。
    private static bool ContainsMapScriptBomb(byte[] data) =>
        data.AsSpan().IndexOf("<bomb"u8) >= 0;
}

// 带越界检查的 LE 读取器，等价于真端 MapDataReader.ReadInt。
//
// 地图头部很短，不做流式抽象，读满即止；越界一律抛出（数据文件损坏必须立刻暴露）。
internal sealed class MapBinReader
{
    private readonly byte[] _data;
    private int _at;

    public MapBinReader(byte[] data) => _data = data;

    public int Remaining => _data.Length - _at;

    public int ReadInt32()
    {
        if (Remaining < 4)
        {
            throw new ArgumentException(
                $"地图文件截断：偏移 {_at} 处不足 4 字节（总长 {_data.Length}）");
        }

        var value = _data[_at] | (_data[_at + 1] << 8) | (_data[_at + 2] << 16) | (_data[_at + 3] << 24);
        _at += 4;
        return value;
    }

    public int ReadByte()
    {
        if (Remaining < 1)
        {
            throw new ArgumentException(
                $"地图文件截断：偏移 {_at} 处不足 1 字节（总长 {_data.Length}）");
        }

        return _data[_at++];
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0 || Remaining < count)
        {
            throw new ArgumentException(
                $"二进制流截断：偏移 {_at} 处不足 {count} 字节（剩余 {Remaining}）");
        }

        var slice = _data.AsSpan(_at, count).ToArray();
        _at += count;
        return slice;
    }

    // [i32 len][ISO-8859-1 字节]，截断到首个 \0；长度非法（<=0、>=256 或超出剩余）返回 null。
    public string? ReadCString()
    {
        if (Remaining < 4)
        {
            return null;
        }

        var length = ReadInt32();
        if (length <= 0 || length >= 256 || Remaining < length)
        {
            return null;
        }

        var text = Encoding.Latin1.GetString(ReadBytes(length));
        var nul = text.IndexOf('\0');
        return nul >= 0 ? text[..nul] : text;
    }
}
