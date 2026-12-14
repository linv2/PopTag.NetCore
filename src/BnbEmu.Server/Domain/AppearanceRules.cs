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
