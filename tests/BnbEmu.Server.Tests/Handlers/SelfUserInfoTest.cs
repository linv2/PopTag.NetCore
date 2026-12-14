using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets.Lobby;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 SelfUserInfoTest 中 handler 相关用例：C→S op310 回自己资料 + 在线列表。
// （54B 包体黄金字节与名牌偏移属 Packets 测试。）
public sealed class SelfUserInfoTest
{
    [Fact]
    public void HandlerSendsSelfInfoAndSessionList()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(96001, "self_user");
        ctx.NewSession(96002, "other_user");

        new SelfUserInfoHandler(ctx.Game).Handle(session, new SelfUserInfoRequest());

        var self = Assert.IsType<SelfUserInfoPacket>(session.SentPackets[0]);
        Assert.NotNull(self.User);
        Assert.IsType<SessionListPacket>(session.SentPackets[1]);
    }
}
