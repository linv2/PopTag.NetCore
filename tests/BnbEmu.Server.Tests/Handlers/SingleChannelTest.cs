using BnbEmu.Server.Configuration;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 单频道：频道表只剩 PopTag-Forever。op 55 只推列表、不主动下发 op 7——
// 客户端 op 7 处理有 pending 硬门控（只有点击发 op 6 才置位），主动包会被
// 登录舞台丢弃、在选频道舞台则弹错误框（2026-12-17 实测+反汇编）。
// 手动点击 op 6 → op 7 是唯一进频道路径；真自动进入需客户端补丁。
public sealed class SingleChannelTest
{
    private static Type[] SentTypes(TestClientSession session) =>
        session.SentPackets.Select(p => p.GetType()).ToArray();

    [Fact]
    public void ChannelCatalogHasSingleNormalChannel()
    {
        var entries = ChannelCatalog.Entries("127.0.0.1");

        var sole = Assert.Single(entries);
        Assert.Equal("PopTag-Forever", sole.Name);
        Assert.Equal(ChannelGrade.Normal, sole.ChannelGrade);
        Assert.False(sole.BigMap);
        // MapNo 即客户端点击时 op 6 携带的 channelId（抓包 E1(10)）。
        Assert.Equal(10, sole.MapNo);
        Assert.Equal(sole, ChannelCatalog.SoleEntry("127.0.0.1"));
    }

    [Fact]
    public void ChannelListPacketsCarrySingleEntry()
    {
        var config = new AppConfig();

        Assert.Single(ChannelsExtraInfoPacket.FromDomain(config).Entries);
        Assert.Single(ChannelsStatePacket.FromDomain(config).Entries);
    }

    [Fact]
    public void StringTableRevisionDoesNotSendUnsolicitedConnectPacket()
    {
        using var ctx = new HandlerTestContext();
        var session = new TestClientSession(ctx.Game);
        var handler = new StringTableRevisionHandler(ctx.Game);

        handler.Handle(session, new StringTableRevisionRequest(1, 2, 3));
        handler.Handle(session, new StringTableRevisionRequest(1, 2, 3));

        Assert.Equal(
            new[]
            {
                typeof(ChannelsExtraInfoPacket),
                typeof(ChannelsStatePacket),
                typeof(ChannelsNoticePacket),
                typeof(ChannelsExtraInfoPacket),
                typeof(ChannelsStatePacket),
                typeof(ChannelsNoticePacket),
            },
            SentTypes(session));
        Assert.DoesNotContain(typeof(ResConnectToSvrPacket), SentTypes(session));
    }

    [Fact]
    public void ManualChannelClickStillWorksAsFallback()
    {
        using var ctx = new HandlerTestContext();
        var session = new TestClientSession(ctx.Game);

        new ReqConnectToSvrHandler(ctx.Game).Handle(
            session, new ReqConnectToSvrRequest(ChannelId: 10, Index: 0));

        var enter = Assert.IsType<ResConnectToSvrPacket>(Assert.Single(session.SentPackets));
        Assert.True(enter.Success);
        Assert.Equal(10, enter.ChannelId);
        Assert.Equal(0, enter.Idx);
    }
}
