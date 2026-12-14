using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Data;

// ============================================================================
// 地图目录服务（真端 CGameMapTmplList 的 .NET 版）
// ============================================================================
// 职责边界：
//   · 只做「数据」：载入 Map/*.bin、按名字/按协议 mapId 建索引、主题聚合。
//   · 不碰协议：谁要用人数上限/等级门槛/会员限制，来查这里，不要自己读字节。
//   · 门面与解析都在本目录：handler → MapCatalog → MapTemplate/MapBinReader。
//
// 两种「地图标识」在此收口，禁止别处再各自 join：
//   · 协议 mapId（C→S op 85/92 的 4 字节字段）= fxdynmapinfo.json 里 flag==0 记录的
//     0-based 下标，由 FxdynMapInfo.Records 决定；
//   · 地图元数据 = Map/<name>.bin，由真端 Map/* 文件决定。
//   Of(mapId) 是两者唯一的连接点。
// ============================================================================

// 协议意义上的「地图引用」：只依赖 fxdynmapinfo.json，不依赖 .bin 是否存在。
//
// 名字与主题编号对所有 flag==0 记录都成立（含 HotRandom 这类没有地图文件的虚拟条目），
// 需要人数/等级等元数据时再用 MapCatalog.Of 换 MapTemplate。
// ThemeId = 记录的 sort_order，即 S→C op 112 里的 themeId。
public sealed record MapRef(int MapId, string Name, int ThemeId);

// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
public static class MapCatalog
{
    // 原路径语义不变：resource/fx/Map 在目标布局下仍位于目标根 resource/fx/Map。
    private const string Dir = "resource/fx/Map";

    private static readonly Lazy<IReadOnlyDictionary<string, MapTemplate>> ByNameLazy = new(LoadAll);

    private static readonly Lazy<IReadOnlyList<MapTemplate>> AllLazy =
        new(() => ByName.Values.ToList().AsReadOnly());

    // fxdynmapinfo 里 flag==0 的记录，顺序即协议 mapId（客户端 CDynamicMapMan 的选图数组）。
    private static readonly Lazy<IReadOnlyList<FxdynRecord>> MapRecordsLazy =
        new(() => FxdynMapInfo.Records.Where(record => record.Flag == 0).ToList().AsReadOnly());

    private static readonly Lazy<IReadOnlyList<MapRef>> RefsLazy = new(() =>
        MapRecordsLazy.Value
            .Select((record, index) => new MapRef(index, record.Name, record.SortOrder))
            .ToList()
            .AsReadOnly());

    // 图名 → 协议地图引用（首个匹配），供怪物模式默认图/三关组换盘查找。
    private static readonly Lazy<IReadOnlyDictionary<string, MapRef>> RefsByNameLazy = new(() =>
    {
        var map = new Dictionary<string, MapRef>(Refs.Count);
        foreach (var mapRef in Refs)
        {
            map.TryAdd(mapRef.Name, mapRef);
        }

        return new ReadOnlyDictionary<string, MapRef>(map);
    });

    private static readonly Lazy<IReadOnlySet<string>> MissingLazy = new(() =>
        Refs.Where(mapRef => !ByName.ContainsKey(mapRef.Name))
            .Select(mapRef => mapRef.Name)
            .ToHashSet());

    private static readonly Lazy<IReadOnlyDictionary<string, int>> ThemeMaxTeamLazy = new(() =>
        All.Where(template => template.ThemeName is not null)
            .GroupBy(template => template.ThemeName!, template => template.MaxTeam)
            .ToDictionary(group => group.Key, group => group.Max()));

    // 图名（"Bula00"）→ 模板，按名字字典序（序数序），保证遍历顺序确定。
    public static IReadOnlyDictionary<string, MapTemplate> ByName => ByNameLazy.Value;

    public static IReadOnlyList<MapTemplate> All => AllLazy.Value;

    // 全部协议 mapId 的地图引用，下标即 mapId。
    public static IReadOnlyList<MapRef> Refs => RefsLazy.Value;

    // fxdynmapinfo 引用了、但没有对应 .bin 的图名。
    //
    // 实测 193 条 flag==0 记录里有 27 条属于该情形（HotRandom / WriggleRandom /
    // BonusExp01 等随机按钮与活动伪条目），属正常现象，只记录不报错。
    public static IReadOnlySet<string> Missing => MissingLazy.Value;

    // 协议 mapId → 地图引用（名字/主题，恒有）；越界返回 null。
    public static MapRef? Ref(int mapId) =>
        mapId >= 0 && mapId < Refs.Count ? Refs[mapId] : null;

    // 图名 → 协议地图引用（flag==0 记录）；找不到返回 null。
    public static MapRef? RefByName(string name) =>
        RefsByNameLazy.Value.TryGetValue(name, out var mapRef) ? mapRef : null;

    // 协议 mapId → 地图模板；没有对应 .bin（随机按钮等）时返回 null。
    public static MapTemplate? Of(int mapId)
    {
        var mapRef = Ref(mapId);
        return mapRef is not null && ByName.TryGetValue(mapRef.Name, out var template)
            ? template
            : null;
    }

    // 协议 mapId → 怪物关卡脚本元数据；非怪物图返回 null。
    public static MonsterStageSpec? MonsterStageOf(int mapId) => Of(mapId)?.MonsterStage;

    // 怪物模式三关组内的下一小关引用（MonPen01→MonPen02→MonPen03→null）。
    // 只有目标地图既存在于 fxdynmapinfo.json（有合法 sort_order）又包含 <StageClearScript> 时才返回。
    public static MapRef? NextMonsterBoard(string mapName)
    {
        var nextName = MonsterStageSpec.NextBoardNameOf(mapName);
        if (nextName is null ||
            !ByName.TryGetValue(nextName, out var template) ||
            template.MonsterStage is null)
        {
            return null;
        }

        return RefByName(nextName);
    }

    // 怪物模式三关组首关归位（MonPen02/MonPen03 → MonPen01）。
    // 若首关存在且包含 <StageClearScript> 则返回其 MapRef，否则返回 null。
    public static MapRef? FirstMonsterBoard(string mapName)
    {
        var firstName = MonsterStageSpec.FirstBoardNameOf(mapName);
        if (firstName is null ||
            !ByName.TryGetValue(firstName, out var template) ||
            template.MonsterStage is null)
        {
            return null;
        }

        return RefByName(firstName);
    }

    // 人数上限；查不到时退回 8 槽（与真端缺模板时的 MAX_SESSION_SLOTS 兜底一致）。
    public static int MaxPlayerOf(int mapId) => Of(mapId)?.MaxPlayer ?? DomainConstants.MaxSessionSlots;

    // 本局出生点数量；查不到时退回 8。
    public static int SpawnCount(int mapId) => Of(mapId)?.MaxPlayer ?? DomainConstants.MaxSessionSlots;

    // 主题内所有地图的最大队伍数（真端 GetThemeMaxMaxPlayer）。
    // 选「主题随机图」时用它判分队，theme 形如 "Theme/Bula"。
    public static int ThemeMaxTeam(string theme) =>
        ThemeMaxTeamLazy.Value.TryGetValue(theme, out var maxTeam) ? maxTeam : 0;

    // 本局出生点排列：只在该图实际存在的出生点里洗牌。
    //
    // 真端 LaunchGameStage：spawns = min(maxPlayer, 8)，然后 random_shuffle(0..spawns-1)。
    // 直接洗 0..7 会给出该 4 人图上并不存在的出生点编号 4..7。
    // rng 传 null 时用 Random.Shared（线程安全，对应原版 Random.Default）；
    // 传入的 Random 实例本身非线程安全，调用方负责串行使用。
    public static int[] SpawnPermutation(int mapId, Random? rng = null)
    {
        rng ??= Random.Shared;
        var permutation = Enumerable.Range(0, SpawnCount(mapId)).ToArray();
        // Fisher-Yates 洗牌（与原版 shuffled 的分布一致；具体排列不要求与 Kotlin 同种子一致）。
        for (var i = permutation.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (permutation[i], permutation[j]) = (permutation[j], permutation[i]);
        }

        return permutation;
    }

    // 客户端 fx.idd 内 Map/* 条目顺序（298 条，字母序）：op112 的 themeId
    // 实际是这张本地表的下标，客户端拿 CPlayMapInfoList[themeId] 的条目名与
    // mapName 做前缀比对，不过就弹 InvalidMapReturnToLobby（CA.exe 0x51F29C，
    // 结论 ~/workspace/rea/invalid-map-findings.md）。扩充地图表（op210 下发
    // 924 条）的 sort_order 是扩充集下标，与本地下标无一相等，不能直接回声。
    // 客户端 fx 已与 Fish PopTag2010 完整包对齐（Map 173→298 条，新增 Kart/
    // MonRobot/MonSeal/MonTurtle/MonUnlimited/Tomb/Zombie 共 125 条），顺序表
    // 随之换 Fish 版：Village10 下标 166（EN）→285（Fish），2026-12-12 真机
    // 按 EN 下标下发弹无效地图复发后修正。前 67 条（Bonus..Ice）下标不变。
    private static IReadOnlyList<string> ClientFxMapOrder => FxdynMapInfo.ClientFxMapOrder;

    // 地图名 → 客户端本地 fx 下标（op112 themeId）；本地无此图返回 null。
    public static int? ClientFxThemeId(string mapName)
    {
        var order = ClientFxMapOrder;
        for (var i = 0; i < order.Count; i++)
        {
            if (string.Equals(order[i], mapName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, MapTemplate> LoadAll()
    {
        var names = ListNames();
        if (names.Count == 0)
        {
            throw new InvalidOperationException(
                $"找不到地图目录 {Dir}（目标根定位与工作目录均已尝试），无法建立地图目录");
        }

        var output = new SortedDictionary<string, MapTemplate>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var data = DataResource.Bytes($"{Dir}/{name}.bin");
            try
            {
                output[name] = MapTemplate.Parse(name, data);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"地图 {name} 解析失败: {exception.Message}", exception);
            }
        }

        // 分组表（Attr/MapGroup）不读：真端只在「练习房限定练习图」与「重生玩法标记」
        // 两处消费，先不做。
        DataLog.Info(
            $"[Map] 载入 {output.Count} 张地图模板，" +
            $"{output.Values.Select(template => template.ThemeName).Where(theme => theme is not null).Distinct().Count()} 个主题");
        return new ReadOnlyDictionary<string, MapTemplate>(output);
    }

    // 枚举 Map 下的 .bin 文件名（不含扩展名，序数排序）。
    // 目录经 DataResource 按目标根定位（CWD→程序目录向上查找），不再有 jar/classpath 分支。
    private static IReadOnlyList<string> ListNames()
    {
        try
        {
            return DataResource.ListFileNames(Dir, "bin");
        }
        catch (InvalidOperationException)
        {
            return Array.Empty<string>();
        }
    }
}
