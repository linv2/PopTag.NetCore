using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace BnbEmu.Server.Data;

// 角色局内基础与上限能力（源自 resource/fx/Attr/BomberAttr.bin）。
public sealed record BomberBaseStats(
    int BomberId,
    string Name,
    int InitSpeed,
    int MaxSpeed,
    int InitBomb,
    int MaxBomb,
    int InitPower,
    int MaxPower)
{
    public static BomberBaseStats Default { get; } = new(
        BomberId: 0,
        Name: "Default",
        InitSpeed: 5,
        MaxSpeed: 7,
        InitBomb: 1,
        MaxBomb: 10,
        InitPower: 1,
        MaxPower: 7);
}

// 局内地面道具逻辑分类，供 Game.Sim 的 ActorBattleStats 能力成长与 AI 价值评估复用。
// 成员顺序即原版 ordinal，禁止重排。
public enum BattleItemCategory
{
    Bomb,
    Power,
    MaxPower,
    Speed,
    MaxSpeed,
    Kick,
    Punch,
    Superman,
    Vehicle,
    Lucci,
    Needle,
    Shield,
    Dart,
    Spring,
    Special,
    Other,
}

// 局内单口袋主动道具类型（对应 ItemAttr.bin d2 > 0 的主动消耗品）。
public enum ActiveItemKind
{
    None,
    Dart,
    Needle,
    Spring,
    Shield,
    Other,
}

// 载具属性定义（源自 resource/fx/Attr/ItemAttr.bin 头部 ShipAttr 段，对应 CA.exe CShipAttr / sub_660974）。
public sealed record ShipSpec(
    int ShipId,
    string Name,
    int Tier,
    int SpeedLevel,
    int TrackSpeedLevel,
    bool CannotEatItem,
    bool CanPassBox,
    bool IsKart,
    bool IsTank);

// 局内道具属性定义（源自 resource/fx/Attr/ItemAttr.bin，对应 CA.exe sub_660974）。
// PocketCount = 单口袋初始使用次数（ItemAttr.bin d2 字段：0 为即时被动/载具，
// >0 为主动道具：飞镖3/弹簧3/盾2/针1）。
// NoDropOnDeath = ItemAttr.bin 尾部 extra[2] != 0：死亡时不参与爆落
//（如金币、任务道具、问号、复活币等；对齐 CA.exe sub_65EBF1 +256 校验）。
public sealed record BattleItemSpec(
    int ItemType,
    string Name,
    string Resource,
    int Weight,
    int PocketCount,
    int Action,
    int Param0,
    int Param1,
    BattleItemCategory Category,
    bool NoDropOnDeath)
{
    // 映射为主动道具逻辑种类（仅 PocketCount > 0 时非 ActiveItemKind.None）。
    // action 取值与原版一致：21=飞镖、23/46=针、26=弹簧、29=盾。
    public ActiveItemKind ActiveKind => PocketCount <= 0
        ? ActiveItemKind.None
        : Action switch
        {
            21 => ActiveItemKind.Dart,
            23 or 46 => ActiveItemKind.Needle,
            26 => ActiveItemKind.Spring,
            29 => ActiveItemKind.Shield,
            _ => ActiveItemKind.Other,
        };
}

// 对战角色属性与道具属性静态目录：
// - resource/fx/Attr/BomberAttr.bin
// - resource/fx/Attr/ItemAttr.bin
//
// 惰性加载的静态只读目录：Lazy<T> 默认 ExecutionAndPublication，线程安全、只解析一次；
// 加载失败时异常被 Lazy 缓存并在后续访问重复抛出（fail-fast，数据文件损坏必须立刻暴露）。
public static class BattleAttrCatalog
{
    // 原路径语义不变：resource/fx/* 在目标布局下仍位于目标根 resource/fx/*。
    private const string BomberAttrPath = "resource/fx/Attr/BomberAttr.bin";
    private const string ItemAttrPath = "resource/fx/Attr/ItemAttr.bin";

    public const long DefaultShieldDurationMs = 2_000L;
    public const long DefaultShieldFlashMs = 1_000L;
    public const int DefaultDeathDropPercentFallback = 60;

    // 移速档位与能力值钳制范围（与原版逐项一致）。
    private const int MinSpeedLevel = 1;
    private const int MaxSpeedLevel = 12;
    private const int MinBombOrPower = 1;
    private const int MaxBombOrPower = 15;

    // 二进制记录布局常量：名字长度上限与每条记录名字之后的定长尾部字节数。
    private const int MaxNameLength = 64;
    private const int BomberRecordMinBytes = 44;
    private const int BomberTailBytes = 40;
    private const int ShipTailBytes = 32;
    private const int ItemRecordMinBytes = 40;
    private const int ItemTailBytes = 32;
    private const int MaxShipCount = 256;

    // 护盾时长钳制（ms）。
    private const long MinShieldDurationMs = 500L;
    private const long MaxShieldDurationMs = 10_000L;
    private const long MinShieldFlashMs = 200L;
    private const int ShieldAction = 29;

    private static readonly Lazy<IReadOnlyList<BomberBaseStats>> BomberStatsByIndexLazy =
        new(LoadBomberAttrs);

    private static readonly Lazy<(int DeathDropPercent, IReadOnlyList<ShipSpec> Ships,
        IReadOnlyList<BattleItemSpec> Items)> ItemAttrTableLazy = new(LoadItemAttrTableWithHeader);

    private static readonly Lazy<IReadOnlyDictionary<int, ShipSpec>> ShipSpecsByIdLazy = new(() =>
    {
        var map = new Dictionary<int, ShipSpec>();
        foreach (var ship in ShipSpecs)
        {
            map[ship.ShipId] = ship;
        }

        return new ReadOnlyDictionary<int, ShipSpec>(map);
    });

    // 角色移速档位（1..12）到像素/秒的换算。
    //
    // 对齐客户端 CA.exe：
    // - CGameStage_Update (0x0055ADDD) 固定每 30 ms（0x1E）推进 1 tick（33.333... tick/s）；
    // - CGOBomber_Update -> sub_464545 (0x00464545) 每 tick 移动 speedLevel 像素；
    // - 因此真实移速为 speedLevel * 1000 / 30 px/s（如 4 档 ≈ 133 px/s，5 档 ≈ 167 px/s，10 档 ≈ 333 px/s）。
    public static long SpeedLevelToPxPerSec(int speedLevel)
    {
        var clamped = Math.Clamp(speedLevel, MinSpeedLevel, MaxSpeedLevel);
        return (clamped * 1000L + 15L) / 30L;
    }

    public static IReadOnlyList<BomberBaseStats> BomberStatsByIndex => BomberStatsByIndexLazy.Value;

    // ItemAttr.bin 头部默认的死亡爆落概率（百分比 0..100，EN 原版为 60）。
    public static int DefaultDeathDropPercent => ItemAttrTableLazy.Value.DeathDropPercent;

    public static IReadOnlyList<ShipSpec> ShipSpecs => ItemAttrTableLazy.Value.Ships;

    public static IReadOnlyList<BattleItemSpec> ItemSpecs => ItemAttrTableLazy.Value.Items;

    public static BomberBaseStats BomberStats(int bomberId) =>
        bomberId >= 0 && bomberId < BomberStatsByIndex.Count
            ? BomberStatsByIndex[bomberId]
            : BomberBaseStats.Default;

    public static BattleItemSpec? ItemSpec(int itemType) =>
        itemType >= 0 && itemType < ItemSpecs.Count ? ItemSpecs[itemType] : null;

    public static BattleItemCategory ItemCategory(int itemType) =>
        ItemSpec(itemType)?.Category ?? BattleItemCategory.Other;

    public static ActiveItemKind ActiveItemKindOf(int itemType) =>
        ItemSpec(itemType)?.ActiveKind ?? ActiveItemKind.None;

    public static bool IsPocketActiveItem(int itemType) =>
        (ItemSpec(itemType)?.PocketCount ?? 0) > 0;

    // 查询护盾道具总持续时长与受击闪烁剩余时长（ms，源自 ItemAttr.bin param0 / param1，
    // 标准值为 2000ms / 1000ms）。
    public static (long TotalMs, long FlashMs) ShieldDurationsMs(int itemType)
    {
        var spec = ItemSpec(itemType);
        if (spec is not null && spec.Action == ShieldAction && spec.Param0 > 0)
        {
            var total = Math.Clamp((long)spec.Param0, MinShieldDurationMs, MaxShieldDurationMs);
            var flash = Math.Clamp((long)spec.Param1, MinShieldFlashMs, total);
            return (total, flash);
        }

        return (DefaultShieldDurationMs, DefaultShieldFlashMs);
    }

    public static bool IsVehicleItem(int itemType) =>
        ItemCategory(itemType) == BattleItemCategory.Vehicle;

    // 该道具被吃掉后在角色阵亡时是否允许爆出（对齐 CA.exe sub_65EBF1：要求存在定义且 extra[2] == 0）。
    public static bool IsDroppableOnDeath(int itemType)
    {
        var spec = ItemSpec(itemType);
        return spec is not null && !spec.NoDropOnDeath;
    }

    public static ShipSpec? ShipSpec(int shipId) =>
        ShipSpecsByIdLazy.Value.TryGetValue(shipId, out var spec) ? spec : null;

    public static ShipSpec? ShipSpecForItem(int itemType)
    {
        var spec = ItemSpec(itemType);
        if (spec is null || spec.Category != BattleItemCategory.Vehicle)
        {
            return null;
        }

        return ShipSpec(spec.Param0);
    }

    // 按 CA.exe sub_65E897 规则将地图 .bin 中的道具名解析为 ItemAttr 下标（-1 表示未命中）：
    // 1. 截断末尾 \0；
    // 2. 先按完整 name 大小写无关匹配；
    // 3. 再将查询名与表项 name 各自剥离 "Item/Item"（9 字节）或 "Item/"（5 字节）前缀后大小写无关匹配。
    // 原版逐条「完整名或剥前缀名任一命中即返回该条」，顺序语义在此原样保留。
    public static int FindItemType(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var nul = query.IndexOf('\0');
        var clean = nul >= 0 ? query[..nul] : query;
        if (clean.Length == 0)
        {
            return -1;
        }

        var strippedQuery = StripItemNamePrefix(clean);
        foreach (var spec in ItemSpecs)
        {
            if (string.Equals(spec.Name, clean, StringComparison.OrdinalIgnoreCase))
            {
                return spec.ItemType;
            }

            if (string.Equals(
                    StripItemNamePrefix(spec.Name), strippedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return spec.ItemType;
            }
        }

        return -1;
    }

    private static string StripItemNamePrefix(string name)
    {
        if (name.StartsWith("Item/Item", StringComparison.OrdinalIgnoreCase))
        {
            return name[9..];
        }

        return name.StartsWith("Item/", StringComparison.OrdinalIgnoreCase) ? name[5..] : name;
    }

    // BomberAttr.bin 逐条解析：[i32 nameLen][name][entryType][initSpeed][maxSpeed]
    // [initBomb][maxBomb][initPower][maxPower][extra×3]，全部 LE i32、名字 ISO-8859-1；
    // 名字长度越界或尾部不足即停（与原版一致，容忍文件尾部填充）。
    public static IReadOnlyList<BomberBaseStats> ParseBomberAttrs(byte[] data)
    {
        var reader = new MapBinReader(data);
        var output = new List<BomberBaseStats>();
        var index = 0;
        while (reader.Remaining >= BomberRecordMinBytes)
        {
            var length = reader.ReadInt32();
            if (length is < 1 or > MaxNameLength || reader.Remaining < length + BomberTailBytes)
            {
                break;
            }

            var name = Encoding.Latin1.GetString(reader.ReadBytes(length));
            reader.ReadInt32(); // entryType
            var initSpeed = Math.Clamp(reader.ReadInt32(), MinSpeedLevel, MaxSpeedLevel);
            var maxSpeed = Math.Clamp(reader.ReadInt32(), initSpeed, MaxSpeedLevel);
            var initBomb = Math.Clamp(reader.ReadInt32(), MinBombOrPower, MaxBombOrPower);
            var maxBomb = Math.Clamp(reader.ReadInt32(), initBomb, MaxBombOrPower);
            var initPower = Math.Clamp(reader.ReadInt32(), MinBombOrPower, MaxBombOrPower);
            var maxPower = Math.Clamp(reader.ReadInt32(), initPower, MaxBombOrPower);
            reader.ReadInt32();
            reader.ReadInt32();
            reader.ReadInt32(); // extra stats
            output.Add(new BomberBaseStats(
                BomberId: index,
                Name: name,
                InitSpeed: initSpeed,
                MaxSpeed: maxSpeed,
                InitBomb: initBomb,
                MaxBomb: maxBomb,
                InitPower: initPower,
                MaxPower: maxPower));
            index++;
        }

        return output.AsReadOnly();
    }

    public static IReadOnlyList<BattleItemSpec> ParseItemAttrs(byte[] data) =>
        ParseItemAttrTableWithHeader(data).Items;

    public static (IReadOnlyList<ShipSpec> Ships, IReadOnlyList<BattleItemSpec> Items)
        ParseItemAttrTable(byte[] data)
    {
        var (_, ships, items) = ParseItemAttrTableWithHeader(data);
        return (ships, items);
    }

    // ItemAttr.bin 布局：头部 [deathDropPct][header1][shipCount]，随后 shipCount 条载具
    // （[shipId][nameLen][name][tier][speed][trackSpeed][flag×5]，flag 1/2/4/5 分别置
    // cannotEatItem/canPassBox/isKart/isTank），其后逐条道具
    // （[nameLen][name][resLen][resource][weight][pocketCount][action][param0][param1]
    // [extra0][extra1][extra2]）。名字/资源串 ISO-8859-1；道具段长度越界即停（容忍尾部填充）。
    public static (int DeathDropPercent, IReadOnlyList<ShipSpec> Ships,
        IReadOnlyList<BattleItemSpec> Items) ParseItemAttrTableWithHeader(byte[] data)
    {
        var reader = new MapBinReader(data);
        if (reader.Remaining < 12)
        {
            throw new ArgumentException($"ItemAttr.bin 截断: len={data.Length}", nameof(data));
        }

        var headerDropPct = reader.ReadInt32();
        if (headerDropPct is < 0 or > 100)
        {
            headerDropPct = DefaultDeathDropPercentFallback;
        }

        reader.ReadInt32(); // header field 1
        var shipCount = reader.ReadInt32();
        if (shipCount is < 0 or > MaxShipCount)
        {
            throw new ArgumentException($"ItemAttr.bin shipCount 非法: {shipCount}", nameof(data));
        }

        var ships = new List<ShipSpec>(shipCount);
        for (var i = 0; i < shipCount; i++)
        {
            var shipId = reader.ReadInt32();
            var nameLength = reader.ReadInt32();
            if (nameLength is < 1 or > MaxNameLength ||
                reader.Remaining < nameLength + ShipTailBytes)
            {
                throw new ArgumentException("ItemAttr.bin ship 条目截断", nameof(data));
            }

            var name = Encoding.Latin1.GetString(reader.ReadBytes(nameLength));
            var tier = reader.ReadInt32();
            var speedLevel = Math.Clamp(reader.ReadInt32(), MinSpeedLevel, MaxSpeedLevel);
            var trackSpeedLevel = Math.Clamp(reader.ReadInt32(), 0, MaxSpeedLevel);
            var cannotEatItem = false;
            var canPassBox = false;
            var isKart = false;
            var isTank = false;
            for (var flagIndex = 0; flagIndex < 5; flagIndex++)
            {
                switch (reader.ReadInt32())
                {
                    case 1: cannotEatItem = true; break;
                    case 2: canPassBox = true; break;
                    case 4: isKart = true; break;
                    case 5: isTank = true; break;
                }
            }

            ships.Add(new ShipSpec(
                ShipId: shipId,
                Name: name,
                Tier: tier,
                SpeedLevel: speedLevel,
                TrackSpeedLevel: trackSpeedLevel,
                CannotEatItem: cannotEatItem,
                CanPassBox: canPassBox,
                IsKart: isKart,
                IsTank: isTank));
        }

        var items = new List<BattleItemSpec>();
        var index = 0;
        while (reader.Remaining >= ItemRecordMinBytes)
        {
            var nameLength = reader.ReadInt32();
            if (nameLength is < 1 or > MaxNameLength || reader.Remaining < nameLength + 4)
            {
                break;
            }

            var name = Encoding.Latin1.GetString(reader.ReadBytes(nameLength));
            var resourceLength = reader.ReadInt32();
            if (resourceLength is < 1 or > MaxNameLength ||
                reader.Remaining < resourceLength + ItemTailBytes)
            {
                break;
            }

            var resource = Encoding.Latin1.GetString(reader.ReadBytes(resourceLength));
            var weight = reader.ReadInt32();
            var pocketCount = Math.Max(reader.ReadInt32(), 0);
            var action = reader.ReadInt32();
            var param0 = reader.ReadInt32();
            var param1 = reader.ReadInt32();
            reader.ReadInt32();
            reader.ReadInt32();
            var extra2 = reader.ReadInt32();
            items.Add(new BattleItemSpec(
                ItemType: index,
                Name: name,
                Resource: resource,
                Weight: weight,
                PocketCount: pocketCount,
                Action: action,
                Param0: param0,
                Param1: param1,
                Category: ClassifyItem(action, param0, name),
                NoDropOnDeath: extra2 != 0));
            index++;
        }

        return (headerDropPct, ships.AsReadOnly(), items.AsReadOnly());
    }

    // action/param0 → 逻辑分类，映射表与原版逐项一致。
    private static BattleItemCategory ClassifyItem(int action, int param0, string name) =>
        action switch
        {
            1 => param0 switch
            {
                1 => BattleItemCategory.Bomb,
                2 => BattleItemCategory.Power,
                3 => BattleItemCategory.Speed,
                4 => BattleItemCategory.Kick,
                5 => BattleItemCategory.Punch,
                6 => BattleItemCategory.MaxPower,
                11 => BattleItemCategory.Superman,
                12 => BattleItemCategory.MaxSpeed,
                _ => name.Contains("Lucci", StringComparison.OrdinalIgnoreCase)
                    ? BattleItemCategory.Lucci
                    : BattleItemCategory.Other,
            },
            2 => BattleItemCategory.Vehicle,
            21 => BattleItemCategory.Dart,
            23 or 45 or 46 => BattleItemCategory.Needle,
            26 => BattleItemCategory.Spring,
            29 => BattleItemCategory.Shield,
            97 or 99 => BattleItemCategory.Lucci,
            11 or 27 or 28 => BattleItemCategory.Special,
            _ => name.Contains("Lucci", StringComparison.OrdinalIgnoreCase)
                ? BattleItemCategory.Lucci
                : BattleItemCategory.Other,
        };

    private static IReadOnlyList<BomberBaseStats> LoadBomberAttrs()
    {
        var result = ParseBomberAttrs(DataResource.Bytes(BomberAttrPath));
        DataLog.Info($"[Attr] 载入 BomberAttr {result.Count} 条角色基础能力");
        return result;
    }

    private static (int, IReadOnlyList<ShipSpec>, IReadOnlyList<BattleItemSpec>)
        LoadItemAttrTableWithHeader()
    {
        var result = ParseItemAttrTableWithHeader(DataResource.Bytes(ItemAttrPath));
        DataLog.Info(
            $"[Attr] 载入 ItemAttr {result.Ships.Count} 条载具定义 / {result.Items.Count} 条局内道具定义 " +
            $"(deathDrop={result.DeathDropPercent}%)");
        return result;
    }
}
