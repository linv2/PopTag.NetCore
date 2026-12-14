using BnbEmu.Server.Packets.Lobby;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 原 HighOpHandlerCompletionTest 移植：高段 125 个 opcode 全部绑定、
// 审计 handler 对通用形状/空包/畸形 payload 不抛异常、不回包。
// 与原版差异：原版把市场实作 op（319/324/325/326/327/328/329/330）也算进
// 「不回包」清单，但这些 handler 本就会回列表/结果包（且 op328 通用形状的
// 关键词串长越界会抛协议异常），原断言只读一个 outbound 包、实际测不出；
// 这里审计 op 仍严格断言不回包，市场 op 改用合法形状单独断言回包。
public sealed class HighOpHandlerCompletionTest
{
    private static readonly int[] TargetOps =
    [
        135, 138, 139, 140, 143, 144, 145, 146, 163, 164, 165, 166, 167, 170,
        171, 173, 174, 175, 176, 266, 268, 269, 270, 271, 275, 279, 280, 282,
        283, 284, 285, 287, 289, 291, 292, 295, 296, 298, 299, 300, 303, 304,
        305, 306, 307, 308, 309, 311, 312, 313, 314, 319, 320, 321, 322, 323,
        324, 325, 326, 327, 328, 329, 330, 332, 333, 334, 335, 336, 337, 338,
        339, 340, 341, 342, 343, 344, 345, 346, 347, 349, 350, 351, 352, 353,
        354, 355, 356, 360, 361, 362, 364, 365, 366, 367, 368, 369, 370, 371,
        372, 373, 374, 375, 376, 377, 378, 380, 381, 382, 383, 384, 385, 386,
        387, 388, 389, 390, 391, 392, 393, 394, 395, 397, 398, 399, 400,
    ];

    // 市场实作 op：合法形状会回包，不进审计清单。
    private static readonly HashSet<int> MarketOps = [319, 324, 325, 326, 327, 328, 329, 330];

    [Fact]
    public void TargetOpsAllBoundAndBattleRegistrationCovers209()
    {
        Assert.Equal(125, TargetOps.Length);
        using var ctx = new BattleHandlerTestContext();
        foreach (var op in TargetOps)
        {
            Assert.True(ctx.Registry.TryGetHandler(op, out _, out _), $"op {op} 未绑定 Handler");
        }

        // 本模块 209 个（激战 39 + 高段 125 + 低段 41 + LoginMisc 4）；
        // 全仓 269 需其余模块注册齐全，由集成测试核对。
        Assert.Equal(209, ctx.Registry.HandlerCount);
    }

    [Fact]
    public void AuditHandlersTolerateGenericAndMalformedPayloadsWithoutReply()
    {
        using var ctx = new BattleHandlerTestContext();
        var generic = Payloads.Build(w =>
        {
            w.WriteByte(1); w.WriteUInt16(2); w.WriteInt32(3); w.WriteString("text");
            w.WriteByte(4); w.WriteUInt16(5); w.WriteInt32(6); w.WriteString("more");
            w.WriteInt32(7); w.WriteInt32(8); w.WriteByte(9);
        });
        var malformedString = Payloads.Build(w => { w.WriteUInt16(30000); w.WriteByte(0x41); });
        var hugeCount = Payloads.Build(w => { w.WriteByte(255); w.WriteUInt16(65535); });

        foreach (var op in TargetOps.Where(op => !MarketOps.Contains(op)))
        {
            ctx.Dispatch(op, []);
            ctx.Dispatch(op, generic);
            ctx.Dispatch(op, malformedString);
            ctx.Dispatch(op, hugeCount);
        }

        Assert.Empty(ctx.Session.SentPackets);
    }

    [Fact]
    public void MarketHandlersReplyWithListsAndResults()
    {
        using var ctx = new BattleHandlerTestContext();

        // op319 进市场：市场列表 + 我的寄售 + Lucci/Cash 余额同步。
        ctx.Dispatch(319, []);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketItemListPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketMyItemListPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketLucciSyncPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketCashSyncPacket);
        ctx.Session.ClearSent();

        // op325 拉列表、op328 按名搜索（空关键词）都回两张列表。
        ctx.Dispatch(325, []);
        ctx.Dispatch(328, Payloads.Build(w => w.WriteString("")));
        Assert.Equal(2, ctx.Session.SentPackets.OfType<UserMarketItemListPacket>().Count());
        ctx.Session.ClearSent();

        // op326 上架不存在的物品引用、op327 下架不存在的寄售、op329 购买越界下标、
        // op330 改价不存在的寄售：都回失败结果包，不抛异常。
        ctx.Dispatch(326, Payloads.Build(w => { w.WriteInt32(999999); w.WriteInt32(100); }));
        ctx.Dispatch(327, Payloads.Build(w => w.WriteInt32(424242)));
        ctx.Dispatch(329, Payloads.Build(w => w.WriteInt32(999)));
        ctx.Dispatch(330, Payloads.Build(w => { w.WriteInt32(424242); w.WriteInt32(100); }));
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketRegisterResultPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketStopResultPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketBuyResultPacket);
        Assert.Contains(ctx.Session.SentPackets, p => p is UserMarketChangePriceResultPacket);
        ctx.Session.ClearSent();

        // op324 离开市场只记日志，不回包。
        ctx.Dispatch(324, []);
        Assert.Empty(ctx.Session.SentPackets);
    }
}
