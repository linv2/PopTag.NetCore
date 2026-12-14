using System.Collections.Generic;

namespace BnbEmu.Server.Domain;

// 新建玩家档案的初始物品与穿戴配置（单一事实源）。
//
// 所有新存档在创建时通过 DefaultInventory() 注入蓝妹妹进阶卡 (2082) 的穿戴状态，
// 之后所有发包仅读取玩家真实库存，不再在发包时临时拼接。
public static class StarterKit
{
    // 进阶卡装备大类（客户端 sub_67884E(16) == 6），复合槽位 = 24×大类 + 子槽
    private const int AdvanceCardGroup = 6;

    // 2082 蓝妹妹的复合槽位 0x94 (148) = 24×6 + 4
    public const int CharDecoCompositeSlot =
        AdvanceCardGroup * InventoryRules.EquipSlotsPerGroup + EquipSlot.CharDeco;

    // 每次调用返回新列表，调用方（PlayerProfile 构造）再复制一份，互不共享可变状态。
    public static IReadOnlyList<UserItemEntry> DefaultInventory() => new[]
    {
        new UserItemEntry(
            ItemId: CharacterRules.MaridEvoCardItemId,
            Count: 1,
            EquipSlot: CharDecoCompositeSlot),
    };
}
