using BnbEmu.Server.Configuration;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 ChinaLoginTest 中 handler 相关用例：首连序列 english/china 差异、
// op1 登录条目端口与服务器组数、op6→op7 通告端口。
// （banner 版本与 op60 china 尾字节属 Networking/Packets 测试。）
public sealed class ChinaLoginTest
{
    private static Type[] SentTypes(BnbEmu.Server.Networking.TestClientSession session) =>
        session.SentPackets.Select(p => p.GetType()).ToArray();

    [Fact]
    public void EnglishFirstSessionSequenceHasNoOp61()
    {
        using var ctx = new HandlerTestContext();
        var session = new BnbEmu.Server.Networking.TestClientSession(ctx.Game);
        // english op0 opcode 后剩 20B。
        new AskFirstSessionHandler(ctx.Game).Handle(session, new AskFirstSessionRequest(20));

        Assert.False(session.IsChinaClient);
        Assert.Equal(
            new[]
            {
                typeof(FirstSessionNotifyPacket),
                typeof(FirstInfoInitPacket),
                typeof(FirstInfoTailPacket),
                typeof(MultiServerInitPacket),
                typeof(CurseFilterTablePacket),
            },
            SentTypes(session));
        var multi = Assert.IsType<MultiServerInitPacket>(session.SentPackets[3]);
        Assert.False(multi.China);
        Assert.Single(multi.MultiServers);
        Assert.All(multi.LoginServers, e => Assert.Equal(ServerConstants.EnglishTcpPort, e.Port));
        Assert.Equal(
            Enumerable.Range(0, 7),
            multi.LoginServers.Select(e => e.Flag).Order());
    }

    [Fact]
    public void ChinaPayloadFirstSessionSequenceHasOp61()
    {
        using var ctx = new HandlerTestContext();
        var session = new BnbEmu.Server.Networking.TestClientSession(ctx.Game);
        // china op0 opcode 后剩 28B。
        new AskFirstSessionHandler(ctx.Game).Handle(session, new AskFirstSessionRequest(28));

        Assert.True(session.IsChinaClient);
        Assert.Equal(
            new[]
            {
                typeof(FirstSessionNotifyPacket),
                typeof(FirstInfoInitPacket),
                typeof(FirstInfoTailPacket),
                typeof(MultiServerNoticePacket),
                typeof(MultiServerInitPacket),
                typeof(CurseFilterTablePacket),
            },
            SentTypes(session));
        var multi = Assert.IsType<MultiServerInitPacket>(session.SentPackets[4]);
        Assert.True(multi.China);
        Assert.Equal(6, multi.MultiServers.Count);
        Assert.All(multi.LoginServers, e => Assert.Equal(ServerConstants.ChinaTcpPort, e.Port));
    }

    [Fact]
    public void ChinaPresetFlagFirstSessionSequenceHasOp61()
    {
        using var ctx = new HandlerTestContext();
        var session = new BnbEmu.Server.Networking.TestClientSession(ctx.Game)
        {
            IsChinaClient = true,
        };
        new AskFirstSessionHandler(ctx.Game).Handle(session, new AskFirstSessionRequest(20));
        Assert.Contains(typeof(MultiServerNoticePacket), SentTypes(session));
    }

    [Fact]
    public void ReqConnectToSvrEchoesIndexAndPortByClientKind()
    {
        using var ctx = new HandlerTestContext();
        var handler = new ReqConnectToSvrHandler(ctx.Game);

        var en = new BnbEmu.Server.Networking.TestClientSession(ctx.Game);
        handler.Handle(en, Payloads.Parse<ReqConnectToSvrRequest>(
            Payloads.Build(w => { w.WriteByte(10); w.WriteInt32(2); })));
        var enResult = Assert.IsType<ResConnectToSvrPacket>(Assert.Single(en.SentPackets));
        Assert.True(enResult.Success);
        Assert.Equal(10, enResult.ChannelId);
        Assert.Equal(2, enResult.Idx);
        Assert.Equal(ServerConstants.EnglishTcpPort, enResult.Port);

        var cn = new BnbEmu.Server.Networking.TestClientSession(ctx.Game) { IsChinaClient = true };
        handler.Handle(cn, new ReqConnectToSvrRequest(10, 0));
        var cnResult = Assert.IsType<ResConnectToSvrPacket>(Assert.Single(cn.SentPackets));
        Assert.Equal(ServerConstants.ChinaTcpPort, cnResult.Port);
    }
}
