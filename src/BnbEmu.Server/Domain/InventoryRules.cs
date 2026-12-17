using System.Collections.Generic;
using BnbEmu.Server.Data;

namespace BnbEmu.Server.Domain;

// 背包与装备槽位领域规则。
public static class InventoryRules
{
    // 每组装备的槽位数量 (客户端 24 个)
    public const int EquipSlotsPerGroup = 24;

    // 消耗品单格最大堆叠上限（CA.exe sub_66817F: cur + buy >= 10000 弹 AmountLimitOver）
    public const int MaxStackCount = 9999;

    // 可堆叠分类（sub_677435）：喇叭 ItemCategory.Speaker、道具袋 ItemCategory.ItemBag，
    // 以及 34/37/40/45/46/47/49 等道具卡分类（基础表未收录，仅客户端映射里出现）。
    // 分类 1 在原表中同样可堆叠（客户端映射原文如此，语义未单独命名，保留裸值并在此注明）。
    private static readonly HashSet<int> StackableCategories = new()
    {
        1,
        ItemCategory.ItemBag,
        ItemCategory.Speaker,
        34, 37, 40, 45, 46, 47, 49,
    };

    // 虽属于可堆叠分类（如 cat 13 ItemCategory.ItemBag），但业务上属于一次性解锁、
    // 仅允许持有 1 个的道具（20069 = Bag Expansion Item/ItemBag2）。
    private static readonly HashSet<int> UniqueItemIds = new() { 20069 };

    // 物品分类是否可堆叠，镜像 CA.exe sub_677435 (0x00677435) + sub_6788D0 (0x006788D0)。
    // 包含喇叭(15)、道具卡(13/34/37/40/45/46/47/49)等消耗品。
    public static bool IsStackableCategory(int category) => StackableCategories.Contains(category);

    // 判断物品是否可堆叠（优先查 ItemDefCatalog，缺省时可回落传入的商品分类）。
    public static bool IsStackableItem(int itemId, int? fallbackCategory = null)
    {
        var category = ItemDefCatalog.Find(itemId)?.Category ?? fallbackCategory;
        return category is not null && IsStackableCategory(category.Value);
    }

    // 判断物品是否属于“全局仅限持有 1 个、不可重复购买”的特例道具。
    public static bool IsUniqueItem(int itemId) => UniqueItemIds.Contains(itemId);

    // category → 装备大类, CA.exe sub_67884E (0x0067884E) 的逐 case 镜像。
    // 0 表示该分类不可穿戴 (客户端 sub_65C81A 第一步就 if (type == 0) return 0)。
    //
    // 大类 → 复合槽位区间 = 24 × 大类 … +23：
    // 4=96~119、5=120~143（纸娃娃）、6=144~167（进阶卡）、7=168~191（道具）、
    // 8=192~215（角色卡）、9=216~239（装扮/背景/名牌）、10=240~263（特效/水泡）。
    // 未单独命名的分类（1/2/5/6/9/20/28/33/36/41/42）是客户端映射原文，保留裸值。
    public static int EquipGroupOfCategory(int category) => category switch
    {
        ItemCategory.CharacterModel => 8,
        1 => 8,
        2 or 9 or 20 or 33 or 36 or 41 => 7,
        ItemCategory.Fanfare or ItemCategory.LevelIconEffect or 6 or ItemCategory.SlotDeco
            or ItemCategory.IdDeco or ItemCategory.GradeDeco
            or ItemCategory.LadderDeco => 9,
        ItemCategory.CharDeco or ItemCategory.Bomb => 10,
        ItemCategory.AdvanceCard => 6,
        ItemCategory.Avatar => 5,
        42 => 4,
        _ => 0,
    };

    // 装备条目的「客户端定位键」= (装备大类, 子槽位)。
    //
    // 用大类参与键值是因为 type 由物品分类推导: 同一个 subSlot 在不同大类里是不同槽位
    // (例如道具栏 cat 13 的 subSlot 13 与装扮背景 cat 10 的 subSlot 13 互不影响)。
    public static (int Group, int Slot) EquipSlotKey(int itemId, int slot) =>
        (EquipGroupOfCategory(ItemDefCatalog.Find(itemId)?.Category ?? -1), slot);

    // 按 itemId 查询装备大类（未知物品返回 -1）
    public static int GroupOfItem(int itemId)
    {
        var category = ItemDefCatalog.Find(itemId)?.Category;
        return category is null ? -1 : EquipGroupOfCategory(category.Value);
    }
}
