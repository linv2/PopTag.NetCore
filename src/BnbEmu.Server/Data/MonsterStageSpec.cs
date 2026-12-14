using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BnbEmu.Server.Data;

// 怪物模式（StageClear / Mode 14）单只怪物模板，直接从 resource/fx/Map/<name>.bin 尾部的
// <StageClearScript> XML 解析，作为唯一事实源。
//
// Id              客户端 CNetObjectMan 紧凑网络对象 ID：Initial == true 的初始怪密集编号
//                 0 until initialCount，Initial == false 的脚本模板紧随其后
//                 （仅用于按 ScriptClass 查找）。
// Type            <InitInfo type="..."/>（如 basicMon、iceMon、StarFishMon、
//                 PudadakMon、bossMon1、BossMon2、BossTurtle、bossRobot、bombmissile 等）
// Hp              <InitInfo life="Max=..."/>，恒 >= 1
// AngerHp         <InitInfo life="Anger=..."/>，Boss 血量降到此值及以下时触发狂暴（0 = 无狂暴）
// Initial         <InitInfo fromStart="true|1"/>：开局即生成在棋盘上
// Boss            <InitInfo boss="true|1"/>：Boss 角色（血量归 0 进入锁泡态而非直接死亡）
// ScriptClass     <InitInfo class="..."/>：动态刷怪 (C136) 24B init 块偏移 16..19 的查找键；缺省退回 Id
// InfluencesClear <InitInfo NoInfluenceGameEnd="1"/> 取反：false 表示无限刷新怪，不计入通关目标
// SettlesOnDefeat 终结型动态海星（StarFishMon、!Initial 且无 <Trigger Type="selfdie"/>）：
//                 确认死亡后客户端可能不发 C137，死亡即视为目标完成
// MaxSelfDamage   该 <ScriptObject> 声明的最大 <Action ... selfDamage="N"/> 数值（0 = 未声明），
//                 仅用于允许 iceMon 的脚本自伤（如 MonPen08 波次生成器）绕过冰冻前置条件
public sealed record MonsterTemplate(
    int Id,
    string Type,
    int Hp,
    int AngerHp,
    bool Initial,
    bool Boss,
    int ScriptClass,
    bool InfluencesClear = true,
    bool SettlesOnDefeat = false,
    int MaxSelfDamage = 0);

// 单张怪物关卡地图的脚本元数据，从 .bin 尾部的 <mapscriptoption> 与 <StageClearScript> 解析。
// Monsters 按紧凑 MonsterTemplate.Id 索引（初始怪位于 0 until InitialCount），只读字典。
public sealed record MonsterStageSpec(
    string MapName,
    long PlayTimeMs,
    long GameEndWaitMs,
    IReadOnlyDictionary<int, MonsterTemplate> Monsters)
{
    // 缺省时限构造（对应原版 playTimeMs/gameEndWaitMs 参数默认值）。
    public MonsterStageSpec(string mapName, IReadOnlyDictionary<int, MonsterTemplate> monsters)
        : this(mapName, DefaultMonsterPlayTimeMs, DefaultMonsterEndWaitMs, monsters)
    {
    }

    public const long DefaultMonsterPlayTimeMs = 120_000L;
    public const long DefaultMonsterEndWaitMs = 5_000L;

    // 开局即存在于棋盘上的初始怪数量（客户端分配网络对象 ID 0 until InitialCount）。
    public int InitialCount => Monsters.Values.Count(monster => monster.Initial);

    // 本关是否存在计入通关条件的 Boss（Boss 关仅以 Boss 为通关目标，召唤小怪不阻塞通关）。
    public bool HasBossObjective => Monsters.Values.Any(monster => monster.Boss && monster.InfluencesClear);

    // 开局时的初始通关目标对象 ID 集合。
    public IReadOnlySet<int> Objectives => Monsters.Values
        .Where(monster => monster.Initial && monster.InfluencesClear &&
                          (!HasBossObjective || monster.Boss))
        .Select(monster => monster.Id)
        .ToHashSet();

    // 按 C136 24B init 块里的 scriptClass 查找刷怪模板。
    public MonsterTemplate? FindByScriptClass(int scriptClass) =>
        Monsters.Values.FirstOrDefault(monster => monster.ScriptClass == scriptClass);

    private static readonly byte[] StageClearMarker = Encoding.ASCII.GetBytes("<StageClearScript");
    private static readonly byte[] MapOptionMarker = Encoding.ASCII.GetBytes("<mapscriptoption");

    private static readonly Regex XmlCommentRegex =
        new("<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex MapOptionRegex =
        new("<mapscriptoption\\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ScriptObjectRegex = new(
        "<ScriptObject\\b[^>]*>(.*?)</ScriptObject>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex InitInfoRegex =
        new("<InitInfo\\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 支持双引号与单引号属性（如 MonTurtle08/13/16 的 NoInfluenceGameEnd='1'）
    private static readonly Regex XmlAttrRegex =
        new("([A-Za-z0-9_]+)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')", RegexOptions.Compiled);
    private static readonly Regex LifeMaxRegex =
        new("max\\s*=\\s*(\\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LifeAngerRegex =
        new("anger\\s*=\\s*(\\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SelfDieRegex =
        new("Type\\s*=\\s*[\"']selfdie[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SelfDamageRegex =
        new("selfDamage\\s*=\\s*[\"'](\\d+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 三关一组的怪物主题命名规则（如 MonPen01..30、Monster01..39、MonSeal01..33、
    // MonTurtle01..27、MonRobot01..27、MonGolem01..27）。
    private static readonly Regex MonsterSeriesRegex =
        new("^(MonPen|Monster|MonSeal|MonTurtle|MonRobot|MonGolem)(\\d{2})$", RegexOptions.Compiled);

    // 推导同主题三关组内的下一小关名（第 1→2、2→3；第 3 关 Boss 关返回 null）。
    // 调用方应再校验目标地图在 MapCatalog 中实际存在且包含 MonsterStageSpec。
    public static string? NextBoardNameOf(string mapName)
    {
        var match = MonsterSeriesRegex.Match(mapName);
        if (!match.Success || !int.TryParse(match.Groups[2].Value, out var num))
        {
            return null;
        }

        if (num <= 0 || num % 3 == 0)
        {
            return null;
        }

        return match.Groups[1].Value + (num + 1).ToString("D2");
    }

    // 将怪物主题三关组内的任意小关归位到第 1 小关（例如 MonPen02/MonPen03 → MonPen01）。
    // 非三关组格式返回 null。
    public static string? FirstBoardNameOf(string mapName)
    {
        var match = MonsterSeriesRegex.Match(mapName);
        if (!match.Success || !int.TryParse(match.Groups[2].Value, out var num))
        {
            return null;
        }

        if (num <= 0)
        {
            return null;
        }

        var firstNum = num - (num - 1) % 3;
        return match.Groups[1].Value + firstNum.ToString("D2");
    }

    // 从 .bin 原始字节中解析 <mapscriptoption> 与 <StageClearScript>。
    // 不含 <StageClearScript> 或不含任何 <ScriptObject>/<InitInfo> 时返回 null。
    public static MonsterStageSpec? ParseFromMapBin(string mapName, byte[] data)
    {
        var stageIndex = IndexOfBytes(data, StageClearMarker);
        if (stageIndex < 0)
        {
            return null;
        }

        var optionIndex = IndexOfBytes(data, MapOptionMarker);
        var start = optionIndex >= 0 && optionIndex < stageIndex ? optionIndex : stageIndex;
        var xml = XmlCommentRegex.Replace(
            Encoding.Latin1.GetString(data, start, data.Length - start), string.Empty);

        var playTimeMs = DefaultMonsterPlayTimeMs;
        var gameEndWaitMs = DefaultMonsterEndWaitMs;
        var optionMatch = MapOptionRegex.Match(xml);
        if (optionMatch.Success)
        {
            var options = ParseAttributes(optionMatch.Groups[1].Value);
            if (options.TryGetValue("playtime", out var playTimeRaw) &&
                long.TryParse(playTimeRaw, out var playTime) && playTime > 0L)
            {
                playTimeMs = playTime;
            }

            if (options.TryGetValue("gameendwaittime", out var endWaitRaw) &&
                long.TryParse(endWaitRaw, out var endWait) && endWait > 0L)
            {
                gameEndWaitMs = endWait;
            }
        }

        var rawList = new List<RawMonster>();
        foreach (Match objectMatch in ScriptObjectRegex.Matches(xml))
        {
            var body = objectMatch.Groups[1].Value;
            var initMatch = InitInfoRegex.Match(body);
            if (!initMatch.Success)
            {
                continue;
            }

            var attrs = ParseAttributes(initMatch.Groups[1].Value);
            var type = attrs.TryGetValue("type", out var typeRaw) ? typeRaw.Trim() : string.Empty;
            if (type.Length == 0)
            {
                continue;
            }

            var life = attrs.TryGetValue("life", out var lifeRaw) ? lifeRaw : string.Empty;
            var hp = Math.Max(ParseRegexInt(LifeMaxRegex, life) ?? 1, 1);
            var angerHp = Math.Max(ParseRegexInt(LifeAngerRegex, life) ?? 0, 0);
            var initial = ParseXmlBool(GetAttr(attrs, "fromstart"));
            var boss = ParseXmlBool(GetAttr(attrs, "boss"));
            var explicitClass = int.TryParse(GetAttr(attrs, "class")?.Trim(), out var classValue)
                ? classValue
                : (int?)null;
            var influencesClear = !ParseXmlBool(GetAttr(attrs, "noinfluencegameend"));
            var hasSelfDie = SelfDieRegex.IsMatch(body);
            var settlesOnDefeat =
                string.Equals(type, "starFishMon", StringComparison.OrdinalIgnoreCase) &&
                !initial && !hasSelfDie;
            var maxSelfDamage = SelfDamageRegex.Matches(body)
                .Select(match => int.TryParse(match.Groups[1].Value, out var value) ? value : (int?)null)
                .Where(value => value is not null)
                .Select(value => value!.Value)
                .DefaultIfEmpty(0)
                .Max();

            rawList.Add(new RawMonster(
                Type: type,
                Hp: hp,
                AngerHp: angerHp,
                Initial: initial,
                Boss: boss,
                ExplicitClass: explicitClass,
                InfluencesClear: influencesClear,
                SettlesOnDefeat: settlesOnDefeat,
                MaxSelfDamage: maxSelfDamage));
        }

        if (rawList.Count == 0)
        {
            return null;
        }

        // 客户端只给 fromStart="true" 的初始怪分配连续网络 ID 0..K-1，跳过休眠脚本模板；
        // 稳定分区保证初始怪按 XML 原顺序密集排在前面，与客户端 CNetObjectMan 一致。
        var ordered = rawList.Where(monster => monster.Initial)
            .Concat(rawList.Where(monster => !monster.Initial))
            .ToList();
        var monsters = new Dictionary<int, MonsterTemplate>(ordered.Count);
        for (var id = 0; id < ordered.Count; id++)
        {
            var raw = ordered[id];
            monsters[id] = new MonsterTemplate(
                Id: id,
                Type: raw.Type,
                Hp: raw.Hp,
                AngerHp: raw.AngerHp,
                Initial: raw.Initial,
                Boss: raw.Boss,
                ScriptClass: raw.ExplicitClass ?? id,
                InfluencesClear: raw.InfluencesClear,
                SettlesOnDefeat: raw.SettlesOnDefeat,
                MaxSelfDamage: raw.MaxSelfDamage);
        }

        return new MonsterStageSpec(
            MapName: mapName,
            PlayTimeMs: playTimeMs,
            GameEndWaitMs: gameEndWaitMs,
            Monsters: new ReadOnlyDictionary<int, MonsterTemplate>(monsters));
    }

    private sealed record RawMonster(
        string Type,
        int Hp,
        int AngerHp,
        bool Initial,
        bool Boss,
        int? ExplicitClass,
        bool InfluencesClear,
        bool SettlesOnDefeat,
        int MaxSelfDamage);

    private static string? GetAttr(IReadOnlyDictionary<string, string> attrs, string key) =>
        attrs.TryGetValue(key, out var value) ? value : null;

    private static int? ParseRegexInt(Regex regex, string input)
    {
        var match = regex.Match(input);
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : null;
    }

    private static Dictionary<string, string> ParseAttributes(string fragment)
    {
        var output = new Dictionary<string, string>();
        foreach (Match match in XmlAttrRegex.Matches(fragment))
        {
            var key = match.Groups[1].Value.ToLowerInvariant();
            var value = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
            output[key] = value;
        }

        return output;
    }

    private static bool ParseXmlBool(string? raw)
    {
        if (raw is null)
        {
            return false;
        }

        var value = raw.Trim().ToLowerInvariant();
        return value is "true" or "1";
    }

    private static int IndexOfBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return -1;
        }

        return haystack.AsSpan().IndexOf(needle);
    }
}
