using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;

namespace BnbEmu.Server.Data;

// 棋盘格静态/动态地形语义分类（源自 TileInfo/TileInfoList.bin int[0..3]）：
// - Empty：空地（可通行、不挡水柱）
// - Wall：不可破坏墙体/建筑（不可通行、直接截断水柱，支持多格左下锚点展开）
// - Box：可破坏普通方块（不可通行、水柱覆盖该格后截断，支持多击耐久）
// - MovableBox：可推可炸方块（不可通行、可随 op 109 推动位移）
// - PassableHide：可穿行躲藏块（草丛/帐篷/冰屋等，可通行、不阻挡角色移动）
// - BarbedWire：实体阻挡但不挡水柱（坦克营铁丝网）
//
// 成员顺序即原版 ordinal（SimBoard 用它存扁平数组），新增值必须放在枚举末尾。
public enum TileKind
{
    Empty,
    Wall,
    Box,
    MovableBox,
    PassableHide,

    // Data[0] == 3 且 Data[1] 四向进入位全为 0：角色四个方向都踏不进去，但水柱可以穿过。
    //
    // 客户端依据 Data[1] 的 4 个方向字节判定能否进入（sub_478376），火焰则只按 Data[0] 传播；
    // 因此 Line01..04 / PoliceLine01..04 这类铁丝网，以及实心 IceHouse00/02/06/08、
    // Building00/02/06/08、Coral 等「可通行类里的实心变体」都属于这一档。
    BarbedWire,
}

// TileKind 的三项语义（原版枚举构造参数 walkable/destructible/blocksFlame）。
public static class TileKindExtensions
{
    public static bool Walkable(this TileKind kind) =>
        kind is TileKind.Empty or TileKind.PassableHide;

    public static bool Destructible(this TileKind kind) =>
        kind is TileKind.Box or TileKind.MovableBox;

    public static bool BlocksFlame(this TileKind kind) =>
        kind is TileKind.Wall or TileKind.Box or TileKind.MovableBox;
}

// TileInfo/TileInfoList.bin 单条方块属性记录（52B = 13 × LE int32）。
// WidthCells/HeightCells = 多格静态建筑占地宽/高（列/行数，至少 1；锚点在左下角向右/向上展开）。
// Durability = 可破坏方块耐久（0/1 = 一炸即毁；>1 如 StrongBox 需多次引爆）。
// IsPinTile = 是否为地面固定钉子/地刺（对齐 CA.exe sub_55C6B0：Data[0]==0 且 *(int16*)(Data+42) >= 10000）。
public sealed record TileInfoSpec(
    string Name,
    int RawType,
    TileKind Kind,
    int WidthCells = 1,
    int HeightCells = 1,
    int Durability = 1,
    bool IsMovable = false,
    bool IsPinTile = false);

// 客户端方块属性目录（resource/fx/TileInfo/TileInfoList.bin，对应 CA.exe CMapObjToTileInfo sub_6B61AF）。
//
// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
public static class TileInfoCatalog
{
    // 原路径语义不变：resource/fx/* 在目标布局下仍位于目标根 resource/fx/*。
    private const string Path = "resource/fx/TileInfo/TileInfoList.bin";

    // 每条记录 Data 属性是 52B 的 hex（104 个 hex 字符）。
    private const int TileDataHexLength = 104;
    private const int PinTileThreshold = 10_000;

    private static readonly Regex TileRegex = new(
        "Name=\"([^\"]+)\"\\s+Data=\"([0-9a-fA-F]{" + TileDataHexLength + "})\"",
        RegexOptions.Compiled);

    private static readonly Lazy<IReadOnlyDictionary<string, TileInfoSpec>> ByNameLazy = new(Load);

    public static IReadOnlyDictionary<string, TileInfoSpec> ByName => ByNameLazy.Value;

    public static TileInfoSpec? OfName(string name) =>
        ByName.TryGetValue(name, out var spec) ? spec : null;

    public static TileInfoSpec? OfObjectId(int objectId)
    {
        if (objectId < 0)
        {
            return null;
        }

        var name = ObjectTableCatalog.NameOf(objectId);
        return name is null ? null : OfName(name);
    }

    // 布局：[i32 xmlLen][XML 文本（ISO-8859-1）...]，XML 内逐条 Name="..." Data="<104 hex>"，
    // Data 是 13 × LE int32 的 hex 编码；只取 f0=类型、f1、f2、f10 四个字段（偏移见下）。
    // 同名条目后条覆盖前条（与原版 LinkedHashMap put 一致，保留首次插入位置）。
    public static IReadOnlyDictionary<string, TileInfoSpec> Parse(byte[] data)
    {
        if (data.Length < 4)
        {
            throw new ArgumentException($"TileInfoList.bin 截断: len={data.Length}", nameof(data));
        }

        var xmlLength = ReadInt32Le(data, 0);
        var xmlEnd = (int)Math.Min(4L + xmlLength, data.Length);
        var xml = Encoding.Latin1.GetString(data, 4, Math.Max(xmlEnd - 4, 0));

        var output = new Dictionary<string, TileInfoSpec>(2560);
        foreach (Match match in TileRegex.Matches(xml))
        {
            var name = match.Groups[1].Value;
            var hex = match.Groups[2].Value;
            var f0 = HexInt32Le(hex, 0);
            var f1 = HexInt32Le(hex, 8);
            var f2 = HexInt32Le(hex, 16);
            var f10 = HexInt32Le(hex, 80);
            var spec = f0 switch
            {
                0 => new TileInfoSpec(
                    Name: name,
                    RawType: 0,
                    Kind: TileKind.Empty,
                    // 对齐 CA.exe sub_55C6B0：Data[0]==0 且 *(int16*)(Data+42) >= 10000 为地面固定钉子
                    IsPinTile: (short)(f10 >> 16) >= PinTileThreshold),
                1 => new TileInfoSpec(
                    Name: name,
                    RawType: 1,
                    Kind: TileKind.Wall,
                    WidthCells: Math.Clamp(f1, 1, 16),
                    HeightCells: Math.Clamp(f2, 1, 16)),
                2 => new TileInfoSpec(
                    Name: name,
                    RawType: 2,
                    Kind: f2 != 0 ? TileKind.MovableBox : TileKind.Box,
                    Durability: Math.Max(f1, 1),
                    IsMovable: f2 != 0),
                3 => new TileInfoSpec(
                    Name: name,
                    RawType: 3,
                    // Data[1] 的低 4 字节是「从四个方向能否踏入」的位（客户端 sub_478376 读取）：
                    // 全 0 = 四面都进不去（铁丝网 / 实心建筑变体），否则可穿行（草丛/帐篷/冰屋等）。
                    Kind: f1 == 0 ? TileKind.BarbedWire : TileKind.PassableHide),
                _ => new TileInfoSpec(
                    Name: name,
                    RawType: f0,
                    Kind: TileKind.Wall),
            };
            output[name] = spec;
        }

        return new ReadOnlyDictionary<string, TileInfoSpec>(output);
    }

    private static IReadOnlyDictionary<string, TileInfoSpec> Load()
    {
        var result = Parse(DataResource.Bytes(Path));
        DataLog.Info($"[Map] 载入 TileInfoList {result.Count} 条方块属性");
        return result;
    }

    private static int ReadInt32Le(byte[] data, int offset) =>
        data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);

    private static int HexInt32Le(string hex, int charOffset)
    {
        var b0 = HexByte(hex, charOffset);
        var b1 = HexByte(hex, charOffset + 2);
        var b2 = HexByte(hex, charOffset + 4);
        var b3 = HexByte(hex, charOffset + 6);
        return b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
    }

    private static int HexByte(string hex, int offset) =>
        (HexNibble(hex[offset]) << 4) | HexNibble(hex[offset + 1]);

    private static int HexNibble(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => 0,
    };
}
