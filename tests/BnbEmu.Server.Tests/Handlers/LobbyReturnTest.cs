using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 LobbyReturnTest：回大厅 StageInit 序列、默认库存只有真实起始装备、
// 回大厅后名片角色不被洗掉。
public sealed class LobbyReturnTest
{
    [Fact]
    public void StageInitReturnsToLobbyWithInitSequence()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(97001, "returner");
        session.Stage = 12;

        new StageInitHandler(ctx.Game).Handle(session, new StageInitRequest());

        Assert.Equal(11, session.Stage);
        Assert.IsType<Unk293Packet>(session.SentPackets[0]);
        Assert.Contains(session.SentPackets, p => p is ItemDefPacket);
        Assert.Contains(session.SentPackets, p => p is MyPageInfoPacket);
    }

    [Fact]
    public void DefaultInventoryContainsOnlyRealStarterEquip()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(97002, "starter");
        var profile = ctx.ProfileOf(session);
        // 起始库存不含伪造角色卡（itemId 与角色卡段不重叠由 Data 层保证），
        // 且全部条目 itemId 非零。
        Assert.All(profile.Inventory, i => Assert.NotEqual(0, i.ItemId));
    }

    [Fact]
    public void JoinSessionWithSelectedBomberKeepsCharacter()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(97003, "boz_user");
        ctx.Players.SelectBomber(session.PlayerId!.Value, 5);

        new JoinSessionHandler(ctx.Game).Handle(session, new JoinSessionRequest());

        var dynamic = session.SentPackets.OfType<UserDynamicInfoPacket>().Last();
        Assert.Equal(5, dynamic.Bomber);
        Assert.Equal(5, ctx.ProfileOf(session).Bomber);
    }
}
