using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Handlers.User;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 BackgroundEquipTest 中 handler 相关用例：背景装备进 Equips 不进背包、
// op198 重建后保留、卸下回 0xFF。
public sealed class BackgroundEquipTest
{
    // 背景类物品（category 背景）与复合槽 220（24×9+4 的背景子槽，见原测试）。
    private static (int ItemId, int Slot) FindBackground()
    {
        var def = ItemDefCatalog.DefaultItems.FirstOrDefault(d => d.Category == ItemCategory.SlotDeco);
        Assert.NotNull(def);
        return (def!.ItemId, 220);
    }

    [Fact]
    public void BackgroundEquipKeptInEquipsNotBag()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(93001, "bg_user");
        var (itemId, slot) = FindBackground();
        // 先把背景物品放进背包。
        ctx.Players.PurchaseItem(session.PlayerId!.Value, itemId, price: 0);

        new ChangeEquipHandler(ctx.Game).Handle(session, new ChangeEquipRequest(9, 2, 0, [new EquipChangeEntry(slot, itemId)], []));

        var after = ctx.ProfileOf(session);
        Assert.Equal(itemId, after.Equips[slot]);
        Assert.Contains(after.Inventory, i => i.ItemId == itemId && i.IsEquipped);
        // op198 重建清单仍带该装备（handler 本身不下发 op198，进频道/商城时全量重建）。
        var packet = UserInventoryPacket.FromDomain(after);
        Assert.Contains(packet.Inventories[0], e => e.ItemId == itemId);
    }

    [Fact]
    public void UnequipReportsBagSlot()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(93002, "bg_user2");
        var (itemId, slot) = FindBackground();
        ctx.Players.PurchaseItem(session.PlayerId!.Value, itemId, price: 0);
        ctx.Players.ApplyEquipChange(session.PlayerId!.Value, [new EquipChangeEntry(slot, itemId)]);

        // 真实客户端卸下上报槽位 0xFF。
        new ChangeEquipHandler(ctx.Game).Handle(session, new ChangeEquipRequest(9, 2, 0, [new EquipChangeEntry(EquipSlot.Bag, itemId)], []));

        var after = ctx.ProfileOf(session);
        Assert.False(after.Equips.ContainsKey(slot));
        Assert.Contains(after.Inventory, i => i.ItemId == itemId && !i.IsEquipped);
    }
}
