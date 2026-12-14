namespace BnbEmu.Server.Domain;

// 装备槽位定义 (CA.exe CUserInventory / CUserInventoryMan):
//
// - 4 (0x04): 角色进阶 / 装扮卡槽位 (CharDeco, 如 itemId 2082 蓝妹妹 LuxuryMarid)
// - 0xFF: 背包伪槽位（只在背包向量中，不占装备槽）
public static class EquipSlot
{
    // 角色进阶 / 装扮卡槽位 (如 2082 蓝妹妹)
    public const int CharDeco = 4;

    // 客户端用来表示「这件物品只在背包里, 没有装备槽」的伪槽位 (0xFF)
    public const int Bag = 0xFF;
}
