using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Data;

// 中文显示名：照抄 PopTag server/.../data/LocalChineseNames.kt（TSV 原在
// src/main/resources/localization/，目标布局下位于 data/localization/），
// 只改显示名，不动资源路径、商品 ID 与地图顺序。
//
// 与 PopTag 版的两处差别（BnbEmu 地图表达 924 条，比 PopTag 的表多）：
// 1. MapGroups 补了 9 个 BnbEmu 自有分组（Extra/Gumiho/Island/Mine/NewXmas/Retro/
//    SnowyFields/Space/Xmas），译名是 BnbEmu 自定的通用主题译法，不是 PopTag 的；
//    其中 Space 与 PopTag 的 "space" 同一主题（太空）。
// 2. Map() 遇未知分组时回落原 display，不抛错——PopTag 的 error() 会在 op 210
//    首次序列化时炸掉整个服务端进程，BnbEmu 的表以后再扩也不应因此崩。
//
// 各 TSV 表惰性加载（Lazy<T> 线程安全、只读一次）；缺失时 DataResource fail-fast。
public static class LocalChineseNames
{
    // 原 src/main/resources/localization/* → 目标 data/localization/*。
    private const string LocalizationDir = "data/localization";

    private static readonly Lazy<IReadOnlyDictionary<int, string>> OfficialItemNamesLazy =
        new(() => LoadIdNames("zh-CN-official-item-names.tsv", skipComments: false));

    // Fish PopTag2010 local_extra_items.tsv 的官方名，按
    // (category, skin_id, target_char_id, param) 对照到本服 item_id 后落表；
    // 官方表（zh-CN-official-item-names）未覆盖的 3670 条靠它补齐。
    private static readonly Lazy<IReadOnlyDictionary<int, string>> FishItemNamesLazy =
        new(() => LoadIdNames("zh-CN-fish-item-names.tsv", skipComments: true));

    // 克隆装扮/表情借供体官方名（用户批准，串名接受）：按
    // (category, target_char_id, param) 对照供体角色同部位官方名落表；
    // 装扮原样借，表情已替换角色前缀。官方/Fish 表未覆盖的 5213 条靠它补齐。
    private static readonly Lazy<IReadOnlyDictionary<int, string>> DonorItemNamesLazy =
        new(() => LoadIdNames("zh-CN-donor-item-names.tsv", skipComments: true));

    private static readonly Lazy<IReadOnlyDictionary<string, string>> NamesLazy = new(() =>
    {
        var map = new Dictionary<string, string>();
        foreach (var file in new[] { "zh-CN-item-names.tsv", "zh-CN-shop-names.tsv" })
        {
            foreach (var line in ReadLines(file))
            {
                var tab = line.IndexOf('\t');
                if (tab < 0)
                {
                    continue;
                }

                map[line[..tab]] = line[(tab + 1)..].Replace("\\n", "\n");
            }
        }

        return map;
    });

    private static readonly Lazy<IReadOnlyDictionary<string, string>> OfficialMapNamesLazy =
        new(() =>
        {
            var map = new Dictionary<string, string>();
            foreach (var line in ReadLines("zh-CN-map-names.tsv"))
            {
                var tab = line.IndexOf('\t');
                if (tab < 0 || line.StartsWith('#'))
                {
                    continue;
                }

                map[line[..tab]] = line[(tab + 1)..];
            }

            return map;
        });

    // 角色英文名 → 国服名（与 Domain.CharacterType 注释一致）
    private static readonly IReadOnlyDictionary<string, string> CharacterNames =
        new Dictionary<string, string>
        {
            ["Dao"] = "皮蛋",
            ["Diz"] = "黑妞",
            ["Moss"] = "小强",
            ["Melvin"] = "葱头",
            ["Marid"] = "蓝蓝",
            ["Boz"] = "宝宝",
            ["Ike"] = "小乖",
            ["Plunk"] = "胖墩",
            ["Daltokki"] = "月野兔",
            ["Su"] = "小忽",
            ["PoshEvie"] = "蓝妹妹",
            ["LuxuryKephi"] = "墩小爷",
            ["SuperUni"] = "超级小乖",
            ["SuperDao"] = "皮蛋超人",
            ["SuperDaltokki"] = "超级月野兔",
            ["SuperMoss"] = "超级小强",
            ["Erini"] = "洋葱妹妹",
            ["SuperDiz"] = "超级黑妞",
            ["Ray"] = "雷",
            ["SuperSu"] = "超级小忽",
            ["Lucy"] = "露西",
            ["SuperRay"] = "超级雷",
            ["SuperLucy"] = "超级露西",
            ["SuperErini"] = "超级洋葱妹妹",
            ["Lodumani"] = "海盗船长",
            ["Santa"] = "圣诞老人",
            ["SuperPoshEvie"] = "超级蓝妹妹",
            ["SuperBoz"] = "超级宝宝",
        };

    private static readonly IReadOnlyDictionary<string, string> MapGroups =
        new Dictionary<string, string>
        {
            ["Bonus"] = "奖励地图",
            ["Bula"] = "宝藏",
            ["Camp"] = "坦克",
            ["Cemetery"] = "墓地",
            ["Cookie"] = "饼干城",
            ["Desert"] = "沙漠",
            ["Factory"] = "工厂",
            ["Forest"] = "森林",
            ["Ice"] = "冰川",
            ["MonRobot"] = "机械帝国",
            ["MonSeal"] = "海皇",
            ["MonTurtle"] = "神秘海域",
            ["MonPen"] = "帝企鹅",
            ["Monster"] = "章鱼岛",
            ["Ocean"] = "大海",
            ["PangLand"] = "金银岛",
            ["Patrit"] = "海盗",
            ["Rabbit"] = "猎场",
            ["Random"] = "随机地图",
            ["Tomb"] = "古墓",
            ["Village"] = "小区",
            ["Wriggle"] = "怪物争霸",
            ["RPG_DesertOcto"] = "冒险·沙漠章鱼",
            ["RPG_Event"] = "冒险·活动",
            ["RPG_ForestGolem"] = "冒险·森林巨人",
            ["RPG_ForestSeal"] = "冒险·森林海豹",
            ["RPG_IceMonPen"] = "冒险·冰雪企鹅",
            ["RPG_MineGolem"] = "冒险·矿山巨人",
            ["RPG_PatritOcto"] = "冒险·海盗章鱼",
            ["RPG_TombSeal"] = "冒险·古墓海豹",
            ["space"] = "太空",
            ["Aqua"] = "水族馆",
            ["BlackLucy"] = "黑露西",
            ["Clover"] = "三叶草",
            ["DarkCastle"] = "黑暗城堡",
            ["Hamster"] = "仓鼠农场",
            ["LovelyRoom"] = "温馨小屋",
            ["MonCity"] = "怪物都市",
            ["Popcade"] = "泡泡街机",
            ["Zombie"] = "僵尸危机",
            ["Kart"] = "赛车",
            ["SandboxHidden"] = "沙盒隐藏",
            ["GM1_MonGolem"] = "GM·石巨人",
            ["S01_MonSeal"] = "海豹·一",
            ["S02_MonSeal"] = "海豹·二",
            ["T01_MonTurtle"] = "海龟·一",
            ["T02_MonTurtle"] = "海龟·二",
            ["R01_MonRobot"] = "机器人·一",
            ["R02_MonRobot"] = "机器人·二",
            ["F01_Mine"] = "矿山·一",
            ["F01_Tomb"] = "古墓·一",
            ["K01_Kart"] = "卡丁车",
            ["K01_KFG"] = "卡丁车FG",
            ["Isactoast"] = "吐司小岛",
            ["ExBula"] = "特别·布拉村",
            ["ExCamp"] = "特别·营地",
            ["ExFactory"] = "特别·工厂",
            ["ExForest"] = "特别·森林",
            ["ExPatrit"] = "特别·海盗船",
            ["ExRandom"] = "特别·随机",
            ["ExTomb"] = "特别·古墓",
            ["ExVillage"] = "特别·城镇",
            ["Extra"] = "特别",
            ["Gumiho"] = "九尾狐",
            ["Island"] = "岛屿",
            ["Mine"] = "矿山",
            ["NewXmas"] = "新圣诞",
            ["Retro"] = "复古",
            ["SnowyFields"] = "雪原",
            ["Space"] = "太空",
            ["Xmas"] = "圣诞",
        };

    private static readonly Regex CharDecoPartRegex =
        new("(?:角色装饰 |CharDeco(?:Adj)? )([A-G])(\\d+)", RegexOptions.Compiled);
    private static readonly Regex AvatarRegex =
        new("([A-Za-z]+) Avatar (\\d+-\\d+)", RegexOptions.Compiled);
    private static readonly Regex EmotionRegex =
        new("([A-Za-z]+) Emotion (\\d+-\\d+)", RegexOptions.Compiled);
    private static readonly Regex DigitsRegex = new("\\d+", RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<string, string> CharDecoParts =
        new Dictionary<string, string>
        {
            ["A"] = "头饰", ["B"] = "面饰", ["C"] = "服装", ["D"] = "背饰",
            ["E"] = "翅膀", ["F"] = "角色饰品", ["G"] = "角色特效",
        };

    // 英文名前缀 → 中文前缀（原名以该前缀开头且余下含数字时套用）。
    private static readonly (string Prefix, string Localized)[] NamePatterns =
    {
        ("Bomb ", "水泡 "), ("Bomb", "水泡 "), ("CharDecoAdj ", "角色装饰 "),
        ("CharDeco ", "角色装饰 "), ("Slot background ", "背景 "),
        ("Slot flag ", "旗帜 "), ("Slot prop ", "摆件 "), ("Slot border ", "边框 "),
        ("LadderDeco ", "段位装饰 "), ("IDDeco ", "名牌 "), ("Fanfare ", "入场特效 "),
        ("GradeDeco ", "段位装饰 "),
    };

    public static string Item(string original, string resource, int category, int itemId)
    {
        // 本地 id 2082 被复用为角色解锁（蓝妹妹进阶卡），而国服同号是无关的蝴蝶装饰。
        if (itemId == CharacterRules.MaridEvoCardItemId && category == ItemCategory.AdvanceCard)
        {
            return "蓝妹妹使用权";
        }

        if (OfficialItemNamesLazy.Value.TryGetValue(itemId, out var official))
        {
            return official;
        }

        if (FishItemNamesLazy.Value.TryGetValue(itemId, out var fish))
        {
            return fish;
        }

        if (DonorItemNamesLazy.Value.TryGetValue(itemId, out var donor))
        {
            return donor;
        }

        if (NamesLazy.Value.TryGetValue(original, out var named))
        {
            return named;
        }

        var partMatch = CharDecoPartRegex.Match(original);
        if (partMatch.Success && partMatch.Index == 0 && partMatch.Length == original.Length)
        {
            var part = CharDecoParts[partMatch.Groups[1].Value];
            return $"{part} {partMatch.Groups[1].Value}{partMatch.Groups[2].Value}";
        }

        // 角色装扮 "<角色> Avatar NN-NNNN"（商城 cat 19 共 4627 条，官方表只覆盖 32 条）：
        // 此前无规则，1888 条落到通用兜底变成“道具 <9 位 itemId>”。
        var avatarMatch = AvatarRegex.Match(original);
        if (avatarMatch.Success && avatarMatch.Index == 0 && avatarMatch.Length == original.Length)
        {
            var who = CharacterNames.TryGetValue(avatarMatch.Groups[1].Value, out var localized)
                ? localized
                : avatarMatch.Groups[1].Value;
            return $"{who}装扮 {avatarMatch.Groups[2].Value}";
        }

        // 表情 "<角色> Emotion T-P"（商城 cat 3，Emotes 子页大类3/子类6）。
        var emotionMatch = EmotionRegex.Match(original);
        if (emotionMatch.Success && emotionMatch.Index == 0 && emotionMatch.Length == original.Length)
        {
            var who = CharacterNames.TryGetValue(emotionMatch.Groups[1].Value, out var localized)
                ? localized
                : emotionMatch.Groups[1].Value;
            return $"{who}表情 {emotionMatch.Groups[2].Value}";
        }

        if (original.Any(c => c is >= '\u3400' and <= '\u9fff'))
        {
            return original;
        }

        foreach (var (prefix, localizedPrefix) in NamePatterns)
        {
            if (original.StartsWith(prefix, StringComparison.Ordinal) &&
                original[prefix.Length..].Any(char.IsDigit))
            {
                return localizedPrefix + original[prefix.Length..];
            }
        }

        var label = resource switch
        {
            _ when resource.StartsWith("BombDeco/", StringComparison.Ordinal) => "水泡",
            _ when resource.StartsWith("CharDeco/", StringComparison.Ordinal) => "角色装饰",
            _ when resource.StartsWith("IDDeco/", StringComparison.Ordinal) => "名牌",
            _ => category switch
            {
                ItemCategory.SlotDeco => "背景装饰",
                ItemCategory.CharDeco => "角色装饰",
                ItemCategory.Bomb => "水泡",
                ItemCategory.AdvanceCard => "角色卡",
                ItemCategory.IdDeco => "名牌",
                ItemCategory.Avatar => "角色装扮",
                21 or 22 or 23 => "套装",
                ItemCategory.LadderDeco => "段位装饰",
                _ => "道具",
            },
        };
        var lastSlash = resource.LastIndexOf('/');
        var code = new string(resource[(lastSlash + 1)..].Where(char.IsDigit).ToArray());
        if (code.Length == 0)
        {
            code = itemId.ToString();
        }

        return $"{label} {code}";
    }

    public static string Map(FxdynRecord record)
    {
        // 国服地图表本身就把这个活动名写成英文。
        if (record.Group == "MonUnlimited")
        {
            return record.Display;
        }

        if (OfficialMapNamesLazy.Value.TryGetValue(record.Name, out var official))
        {
            return official;
        }

        if (record.Name == "HotRandom")
        {
            return "热门随机";
        }

        // 未知分组回落英文原名（不断言、不抛错）：BnbEmu 的表以后再扩也不应炸掉 op 210。
        if (!MapGroups.TryGetValue(record.Group, out var group))
        {
            return record.Display;
        }

        if (record.Display.Contains("Random", StringComparison.OrdinalIgnoreCase) ||
            (record.Subtype != 0 && record.Stage == "none"))
        {
            return $"{group}·随机";
        }

        var suffix = string.Join("-", DigitsRegex.Matches(record.Display).Select(match => match.Value));
        return suffix.Length == 0 ? group : $"{group} {suffix}";
    }

    private static IReadOnlyDictionary<int, string> LoadIdNames(string file, bool skipComments)
    {
        var map = new Dictionary<int, string>();
        foreach (var line in ReadLines(file))
        {
            var tab = line.IndexOf('\t');
            if (tab < 0 || (skipComments && line.StartsWith('#')))
            {
                continue;
            }

            map[int.Parse(line[..tab])] = line[(tab + 1)..];
        }

        return map;
    }

    private static string[] ReadLines(string file) =>
        DataResource.Text($"{LocalizationDir}/{file}").Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
}
