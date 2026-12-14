using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Handlers.Shop;
using BnbEmu.Server.Handlers.User;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 ShopTest 中 handler 相关用例：进商城序列、退出舞台同步、购买/充值/装备。
// （op198/op65 黄金字节与目录哈希属 Packets/Data 测试。）
public sealed class ShopTest
{
    [Fact]
    public void EnterShopRecordsReturnStageAndSendsSequence()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91001, "shopper");
        session.Stage = 11;

        new EnterShopHandler(ctx.Game).Handle(session, new EnterShopRequest(0));

        Assert.Equal(11, session.ShopReturnStage);
        Assert.Equal(14, session.Stage);
        // 原版 EnterShopReq 依序下发 op259 结果 → op17 进舞台 → op201 点券余额。
        Assert.Equal(
            new[]
            {
                typeof(EnterShopResultPacket),
                typeof(EnterShopStagePacket),
                typeof(CashBalancePacket),
            },
            session.SentPackets.Select(p => p.GetType()));
        var stage = Assert.IsType<EnterShopStagePacket>(session.SentPackets[1]);
        Assert.Equal(PlayerProfile.DefaultLucci, stage.Lucci);
    }

    [Fact]
    public void ShopExitStageStateTriggersChangeStageToLobby()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91002, "shop_exit");
        session.Stage = 14;
        session.ShopReturnStage = 11;

        // 真实日志退出商城 payload = 5A -> Encode1(0)。
        var request = Payloads.Parse<StageStateSyncRequest>([0x5A]);
        Assert.Equal(0, request.StageState);
        new StageStateSyncHandler(ctx.Game).Handle(session, request);

        var change = Assert.IsType<ChangeStagePacket>(Assert.Single(session.SentPackets));
        Assert.Equal(11, change.StageId);
        Assert.Equal(11, session.Stage);
    }

    [Fact]
    public void ShopEnterStageStateHasNoResponse()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91003, "shop_enter");
        session.Stage = 14;

        // 进商城上报 5B -> Encode1(1)，只是通知。
        new StageStateSyncHandler(ctx.Game).Handle(
            session, Payloads.Parse<StageStateSyncRequest>([0x5B]));
        Assert.Empty(session.SentPackets);
    }

    [Fact]
    public void ShopExitFromRoomReturnsToRoom()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91004, "shop_room");
        session.Stage = 14;
        session.ShopReturnStage = 12;

        new StageStateSyncHandler(ctx.Game).Handle(session, new StageStateSyncRequest(0));
        var change = Assert.IsType<ChangeStagePacket>(Assert.Single(session.SentPackets));
        Assert.Equal(12, change.StageId);
    }

    [Fact]
    public void BuyItemSuccessChargesAndSyncsInventory()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91005, "buyer");
        var profile = ctx.ProfileOf(session);
        // 找一件未拥有、Lucci 价的商品。
        var entry = ShopCatalogData.DefaultItems.First(e =>
            e.Currency == ShopCurrency.Lucci && e.Price > 0 &&
            profile.Inventory.All(i => i.ItemId != e.ItemId));
        var before = profile.Lucci;

        // 原版请求体 E4(prodId)+E4(arg)+E1(flag)。
        var payload = Payloads.Build(w =>
        {
            w.WriteInt32(entry.ProdId);
            w.WriteInt32(0);
            w.WriteByte(0);
        });
        new BuyItemHandler(ctx.Game).Handle(
            session, Payloads.Parse<BuyItemRequest>(payload));

        var result = Assert.IsType<BuyItemResultPacket>(session.SentPackets[0]);
        Assert.Equal(BuyResult.Success, result.Type);
        Assert.Contains(session.SentPackets, p => p is UserDynamicInfoValuePacket);
        // 原版购买成功只回 op202 结果 + op122 余额同步，背包靠后续 op198 全量重建。
        Assert.DoesNotContain(session.SentPackets, p => p is UserInventoryPacket);
        Assert.Equal(before - entry.Price, ctx.ProfileOf(session).Lucci);
        Assert.Contains(ctx.ProfileOf(session).Inventory, i => i.ItemId == entry.ItemId);
    }

    [Fact]
    public void BuyItemShortPacketIgnoredAndUnknownProdIdRejected()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91006, "buyer2");
        var handler = new BuyItemHandler(ctx.Game);

        // 短包（<4B）原版直接忽略；Parse 宽容保留未读字节，用 ParsePartial。
        handler.Handle(session, Payloads.ParsePartial<BuyItemRequest>([0x5B]));
        Assert.Empty(session.SentPackets);

        handler.Handle(session, new BuyItemRequest(int.MaxValue, 0, 0));
        // 未知 prodId 原版回 op202 错误 + op122 余额同步两包。
        Assert.Equal(2, session.SentPackets.Count);
        var result = Assert.IsType<BuyItemResultPacket>(session.SentPackets[0]);
        Assert.NotEqual(BuyResult.Success, result.Type);
    }

    [Fact]
    public void ChargeNxAddsCashAndSyncsBalance()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(91007, "charger");
        var before = ctx.ProfileOf(session).Cash;

        new ChargeNxHandler(ctx.Game).Handle(session, new ChargeNxRequest());

        // 原版 ChargeNxReq 同时下发 op201 点券余额与 op122 金币同步。
        Assert.Equal(2, session.SentPackets.Count);
        var balance = Assert.IsType<CashBalancePacket>(session.SentPackets[0]);
        Assert.Equal(before + ChargeNxHandler.ChargeNxAmount, balance.Cash);
        Assert.Equal(balance.Cash, ctx.ProfileOf(session).Cash);
        var lucci = Assert.IsType<UserDynamicInfoValuePacket>(session.SentPackets[1]);
        Assert.Equal(ctx.ProfileOf(session).Lucci, lucci.Value);
    }

    [Fact]
    public void ChangeEquipAfterPurchasePayload()
    {
        // 商城购买 Bomb 655 后客户端回的 C→S op 273 (action=2)：
        //   E1(2) E1(0) E2(2) [E1(0x94) E4(2082)] [E1(0xFF) E4(930000655)]
        var payload = Payloads.Build(w =>
        {
            w.WriteByte(2);
            w.WriteByte(0);
            w.WriteUInt16(2);
            w.WriteByte(0x94);
            w.WriteInt32(2082);
            w.WriteByte(0xFF);
            w.WriteInt32(930000655);
        });
        var request = Payloads.Parse<ChangeEquipRequest>(payload);
        Assert.Equal(2, request.Action);
        Assert.Equal(
            new[] { new EquipChangeEntry(0x94, 2082), new EquipChangeEntry(0xFF, 930000655) },
            request.Items);
    }
}
