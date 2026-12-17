using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;

namespace BnbEmu.Server.Domain;

// 外观相关字段的取值规则（供各下发包共用）。
public static class AppearanceRules
{
    // 名牌样式序号 0 = 未穿戴。
    public const int NoNamePlateStyle = 0;

    // 进场特效样式序号 255 = 未穿戴（客户端读为 -1）；有效样式上限 254。
    public const int NoFanfareStyle = 255;
    public const int MaxFanfareStyle = 254;

    // 等级内经验千分比上限。
    public const int ExpPercentMax = 999;

    // 官方默认勋章效果物品 item_id（抓包 op72/op254 对所有玩家恒填 50）。
    // 客户端 0x00694982 按此 id 查物品定义，skin→Level/Rotate%03d、
    // param→Level/Twinkle%03d；定义须随 op60 下发（item_def.json 已补条目，
    // skin/param 取资源存在的 000 号，官方原值待实测确认 TODO）。
    public const int DefaultLevelIconEffectItemId = 50;

    // 段位背景样式号 0 = 未穿戴（客户端 GradeDeco 加载要求样式号 >0 且段位 1..10）。
    public const int NoGradeDecoStyle = 0;

    // 已穿戴名牌的样式序号（0 = 未穿戴）。
    //
    // 名牌 = ItemCategory.IdDeco（Icon/ItemIDdeco_C###），客户端 CA.exe 0x00694232
    // 按 "IDDeco/IDDeco_C%03d" 载入贴图，序号即 ItemDefEntry.SkinId；
    // 基础表样本 2441 category=18 Icon/ItemIDdeco_C001 skinId=1。
    //
    // 装备大类 = 9（sub_67884E: category 10/18 → 大类 9，槽位 216~239），
    // 因此从 PlayerProfile.Equips 里按物品定义分类筛即可，不必解析槽位。
    public static int NamePlateStyle(PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return NamePlateStyle(profile.Equips);
    }

    public static int NamePlateStyle(IReadOnlyDictionary<int, int> equips)
    {
        ArgumentNullException.ThrowIfNull(equips);
        foreach (var (_, itemId) in equips.OrderBy(entry => entry.Key))
        {
            if (itemId == 0)
            {
                continue;
            }

            var def = ItemDefCatalog.Find(itemId);
            if (def is not null && def.Category == ItemCategory.IdDeco)
            {
                return Math.Max(def.SkinId, NoNamePlateStyle);
            }
        }

        return NoNamePlateStyle;
    }

    // 已穿戴进场特效的样式序号（255 = 未穿戴，客户端读为 -1）。
    //
    // 进场特效 = ItemCategory.Fanfare（Item/Fanfare###），大类 9（槽位 216~239），
    // 对应 SetPlayer 头部 enterEffectId，客户端 CA.exe sub_4D70D5 播放 "Fanfare%03d"。
    public static int FanfareStyle(PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return FanfareStyle(profile.Equips);
    }

    public static int FanfareStyle(IReadOnlyDictionary<int, int> equips)
    {
        ArgumentNullException.ThrowIfNull(equips);
        foreach (var (_, itemId) in equips.OrderBy(entry => entry.Key))
        {
            if (itemId == 0)
            {
                continue;
            }

            var def = ItemDefCatalog.Find(itemId);
            if (def is not null && def.Category == ItemCategory.Fanfare)
            {
                return def.SkinId is >= 0 and <= MaxFanfareStyle ? def.SkinId : NoFanfareStyle;
            }
        }

        return NoFanfareStyle;
    }

    // 勋章效果（等级图标特效）物品 item_id：已穿戴 cat5 物品优先，
    // 未穿戴回官方默认 50。列表条目（op72/op254/op100 同布局字段）填此值，
    // 填 0 客户端会清空特效对象、Rotate/Twinkle 叠加不显示。
    public static int LevelIconEffectItemId(PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return LevelIconEffectItemId(profile.Equips);
    }

    public static int LevelIconEffectItemId(IReadOnlyDictionary<int, int> equips)
    {
        ArgumentNullException.ThrowIfNull(equips);
        foreach (var (_, itemId) in equips.OrderBy(entry => entry.Key))
        {
            if (itemId == 0)
            {
                continue;
            }

            var def = ItemDefCatalog.Find(itemId);
            if (def is not null && def.Category == ItemCategory.LevelIconEffect)
            {
                return itemId;
            }
        }

        return DefaultLevelIconEffectItemId;
    }

    // 已穿戴段位背景样式号（0 = 未穿戴）：cat28 GradeDeco 的 target_char_id
    // 即 GradeDeco_S%03d 的 S###（客户端 0x006935A6 加载，资料页初始化同取法）。
    // 注意列表绘制还要求段位 Grade 在 1..10 才画背景，服务端暂无段位数据填 0。
    public static int GradeDecoStyle(PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return GradeDecoStyle(profile.Equips);
    }

    public static int GradeDecoStyle(IReadOnlyDictionary<int, int> equips)
    {
        ArgumentNullException.ThrowIfNull(equips);
        foreach (var (_, itemId) in equips.OrderBy(entry => entry.Key))
        {
            if (itemId == 0)
            {
                continue;
            }

            var def = ItemDefCatalog.Find(itemId);
            if (def is not null && def.Category == ItemCategory.GradeDeco)
            {
                return Math.Max(def.TargetCharId, NoGradeDecoStyle);
            }
        }

        return NoGradeDecoStyle;
    }

    // 等级内的经验千分比 0..999。
    //
    // 等级模型（PlayerService.SettleMatch）里 exp 本身就是「本级内的千分比」
    // (满 1000 升级)，客户端经验环按 60 * v / 999 画 (sub_5056EB)，与结算包
    // (op 100 / GameResult E2 EXP%) 同一量纲。
    public static int ExpPercent(PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Math.Clamp(profile.Exp, 0, ExpPercentMax);
    }
}
