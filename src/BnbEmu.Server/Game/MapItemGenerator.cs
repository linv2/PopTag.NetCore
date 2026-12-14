// 移植自 BnbEmu main/kotlin/bnbemu/server/MapItemGenerator.kt（基线 e5f5491），逐函数对照，LCG/查表语义与原版一致。
using System.Collections.Concurrent;
using BnbEmu.Server.Data;

namespace BnbEmu.Server.Game;

/// <summary>单格或开局地面预计算道具条目。</summary>
public sealed record PrecomputedItemEntry(int ItemSeq, int ItemType, int Row, int Col);

/// <summary>
/// 单局开局前根据地图模板与 randomSeed 预计算的道具分布结果：
/// - <see cref="InitialGroundItems"/>：空地（blockTileId == -1）命中定点表而于开局即落地的可见道具；
/// - <see cref="CellHiddenItems"/>：行主序 width * height 数组，记录每个初始可破坏方块内隐藏的道具；
/// - <see cref="ItemTypeBySeq"/>：itemSeq → itemType 不可变映射，供可推箱位移或客户端 op 154 校验回查。
/// </summary>
public sealed record PrecomputedMapItems(
    IReadOnlyList<PrecomputedItemEntry> InitialGroundItems,
    PrecomputedItemEntry?[] CellHiddenItems,
    IReadOnlyDictionary<int, int> ItemTypeBySeq)
{
    public static readonly PrecomputedMapItems Empty = new(
        Array.Empty<PrecomputedItemEntry>(),
        Array.Empty<PrecomputedItemEntry?>(),
        new Dictionary<int, int>());
}

/// <summary>
/// 与 CA.exe 1:1 对齐的开局道具预计算器（对应 sub_565190 + CItemMan sub_65F184 / sub_65EA7A / sub_65EB60 / sub_65DF2B / sub_65E333）。
/// 服务端与客户端使用同一个 GameStartMapInfo (op 112).randomSeed 运行完全相同的 MSVC LCG 与查表逻辑，
/// 从而在无真人客户端参与的无头模拟、以及 Bot 拾取箱内道具时都能准确掌握每个 itemSeq 对应的 itemType。
/// </summary>
public static class MapItemGenerator
{
    private const int PoolSize = 32_768;
    private const int MaxPoolCursor = 0x7FFF;
    private const int EmptyItem = 255;
    private const int MaxStaticItemSeq = 600;
    private const int MaxItemSlots = 1_000;
    private const int PracticeExcludedItemType = 134; // QuestionMark
    private static readonly int[] ZombieCountScale = [13, 25, 38, 50, 63, 75, 88, 100];

    private sealed record ResolvedFixedItem(int ItemType, int Row, int Col, int Probability);

    private sealed record PoolCacheKey(int TemplateId, int ChannelGrade, int ActivePlayerCount);

    private sealed class PreparedTemplateData(MapTemplate template, IReadOnlyList<ResolvedFixedItem> fixedItems, int[] pool)
    {
        public MapTemplate Template { get; } = template;
        public IReadOnlyList<ResolvedFixedItem> FixedItems { get; } = fixedItems;
        public int[] Pool { get; } = pool;
    }

    private static readonly ConcurrentDictionary<PoolCacheKey, PreparedTemplateData> DefaultPoolCache = new();

    public static PrecomputedMapItems Generate(
        MapTemplate template,
        int randomSeed,
        int channelGrade = 0,
        bool isPracticeMode = false,
        int activePlayerCount = 2,
        IReadOnlyList<BattleItemSpec>? itemSpecs = null,
        Func<string, int>? itemTypeResolver = null)
    {
        var specs = itemSpecs ?? BattleAttrCatalog.ItemSpecs;
        var resolver = itemTypeResolver ?? BattleAttrCatalog.FindItemType;
        var width = template.Width;
        var height = template.Height;
        var cellCount = width * height;
        if (cellCount <= 0 || specs.Count == 0)
        {
            return PrecomputedMapItems.Empty;
        }

        PreparedTemplateData prepared;
        if (itemSpecs is null && itemTypeResolver is null)
        {
            var cacheKey = new PoolCacheKey(
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(template),
                channelGrade,
                Math.Clamp(activePlayerCount, 1, 8));
            if (DefaultPoolCache.TryGetValue(cacheKey, out var cached) && ReferenceEquals(cached.Template, template))
            {
                prepared = cached;
            }
            else
            {
                var overrides = BuildOverrides(template, channelGrade, resolver);
                var fixedItems = BuildFixedItems(template, channelGrade, resolver);
                var pool = BuildProbabilityPool(template, channelGrade, activePlayerCount, specs, overrides);
                prepared = new PreparedTemplateData(template, fixedItems, pool);
                if (DefaultPoolCache.Count < 2048)
                {
                    DefaultPoolCache[cacheKey] = prepared;
                }
            }
        }
        else
        {
            var overrides = BuildOverrides(template, channelGrade, resolver);
            var fixedItems = BuildFixedItems(template, channelGrade, resolver);
            var pool = BuildProbabilityPool(template, channelGrade, activePlayerCount, specs, overrides);
            prepared = new PreparedTemplateData(template, fixedItems, pool);
        }

        var fixedList = prepared.FixedItems;
        var poolArr = prepared.Pool;

        var rngState = randomSeed;
        var nextItemSeq = 0;
        var initialGroundItems = new List<PrecomputedItemEntry>();
        var cellHiddenItems = new PrecomputedItemEntry?[cellCount];
        var itemTypeBySeq = new Dictionary<int, int>();

        int NextRand15()
        {
            rngState = unchecked(rngState * 214013 + 2531011);
            return (int)((uint)rngState >> 16) & 0x7FFF;
        }

        PrecomputedItemEntry? TryAllocFixed(int row, int col)
        {
            if (nextItemSeq >= MaxStaticItemSeq || fixedList.Count == 0)
            {
                return null;
            }

            var probTable = new int[100];
            Array.Fill(probTable, EmptyItem);
            var pCursor = 0;
            var chosenType = EmptyItem;
            foreach (var fx in fixedList)
            {
                if (fx.Col != col || fx.Row != row)
                {
                    continue;
                }

                var prob = fx.Probability;
                if (prob == 100)
                {
                    pCursor = 100;
                    chosenType = fx.ItemType;
                    break;
                }

                if (prob is < 1 or > 99)
                {
                    break;
                }

                var limit = Math.Min(100 - pCursor, prob);
                for (var i = 0; i < limit; i++)
                {
                    probTable[pCursor + i] = fx.ItemType;
                }

                pCursor += limit;
                if (pCursor >= 100)
                {
                    break;
                }
            }

            if (pCursor <= 0)
            {
                return null;
            }

            if (chosenType == EmptyItem)
            {
                chosenType = probTable[NextRand15() % 100];
                if (chosenType == EmptyItem)
                {
                    return null;
                }
            }

            var seq = nextItemSeq++;
            var entry = new PrecomputedItemEntry(seq, chosenType, row, col);
            itemTypeBySeq[seq] = chosenType;
            return entry;
        }

        PrecomputedItemEntry? TryAllocBoxItem(int row, int col)
        {
            if (nextItemSeq >= MaxItemSlots)
            {
                return null;
            }

            if (TryAllocFixed(row, col) is { } fixedEntry)
            {
                return fixedEntry;
            }

            var item = poolArr[NextRand15()];
            if (nextItemSeq >= MaxStaticItemSeq)
            {
                return null;
            }

            if (item == EmptyItem)
            {
                return null;
            }

            if (isPracticeMode && item == PracticeExcludedItemType)
            {
                return null;
            }

            var seq = nextItemSeq++;
            var entry = new PrecomputedItemEntry(seq, item, row, col);
            itemTypeBySeq[seq] = item;
            return entry;
        }

        // 严格按 CA.exe sub_565190 行主序 (row 0..height-1, col 0..width-1) 遍历棋盘
        for (var row = 0; row < height; row++)
        {
            for (var col = 0; col < width; col++)
            {
                var tile = template.InitialTileAt(row, col);
                if (tile.Kind is TileKind.Box or TileKind.MovableBox)
                {
                    cellHiddenItems[row * width + col] = TryAllocBoxItem(row, col);
                }
                else if (tile.BlockTileId == -1)
                {
                    if (TryAllocFixed(row, col) is { } ground)
                    {
                        initialGroundItems.Add(ground);
                    }
                }
            }
        }

        return new PrecomputedMapItems(initialGroundItems, cellHiddenItems, itemTypeBySeq);
    }

    private static Dictionary<int, int> BuildOverrides(
        MapTemplate template,
        int channelGrade,
        Func<string, int> itemTypeResolver)
    {
        var overrides = new Dictionary<int, int>();
        foreach (var ov in template.ItemTable.WeightOverrides)
        {
            var type = itemTypeResolver(ov.ItemName);
            if (type != -1 && !IsChannelFilteredItem(channelGrade, type))
            {
                overrides[type] = ov.Count;
            }
        }

        return overrides;
    }

    private static IReadOnlyList<ResolvedFixedItem> BuildFixedItems(
        MapTemplate template,
        int channelGrade,
        Func<string, int> itemTypeResolver)
    {
        var raw = template.ItemTable.FixedItems;
        if (raw.Count == 0)
        {
            return Array.Empty<ResolvedFixedItem>();
        }

        var result = new List<ResolvedFixedItem>(raw.Count);
        foreach (var fx in raw)
        {
            var type = itemTypeResolver(fx.ItemName);
            // 对齐 CA.exe sub_65F184: 任一定点道具未在 ItemAttr 命中时清零定点表并跳过后续条目
            if (type == -1)
            {
                return Array.Empty<ResolvedFixedItem>();
            }

            if (!IsChannelFilteredItem(channelGrade, type))
            {
                result.Add(new ResolvedFixedItem(type, fx.Row, fx.Col, fx.Probability));
            }
        }

        return result;
    }

    private static int[] BuildProbabilityPool(
        MapTemplate template,
        int channelGrade,
        int activePlayerCount,
        IReadOnlyList<BattleItemSpec> itemSpecs,
        IReadOnlyDictionary<int, int> overrides)
    {
        var pool = new int[PoolSize];
        Array.Fill(pool, EmptyItem);
        var isZombie = template.Name.StartsWith("Zombie", StringComparison.OrdinalIgnoreCase);
        var probScale = template.ItemTable.ItemSpawnProb;
        var cursor = 0;

        foreach (var spec in itemSpecs)
        {
            var type = spec.ItemType;
            if (IsChannelFilteredItem(channelGrade, type))
            {
                continue;
            }

            var count = overrides.TryGetValue(type, out var ov) ? ov : spec.Weight * probScale / 100;
            if (isZombie && type == 2 && count > 0 && activePlayerCount is >= 1 and <= 8)
            {
                count = count * ZombieCountScale[activePlayerCount - 1] / 100;
            }

            if (count <= 0)
            {
                continue;
            }

            if (cursor + count > MaxPoolCursor)
            {
                break;
            }

            for (var i = 0; i < count; i++)
            {
                pool[cursor + i] = type;
            }

            cursor += count;
        }

        return pool;
    }

    /// <summary>对应 CA.exe sub_6789E1(channelGrade, itemType)：新手频道禁用骷髅/绿魔/飞艇/乌龟。</summary>
    private static bool IsChannelFilteredItem(int channelGrade, int itemType) =>
        channelGrade == 1 && itemType >= 7 &&
        (itemType <= 8 || itemType == 11 || itemType == 25 || itemType == 27 || itemType == 29);
}
