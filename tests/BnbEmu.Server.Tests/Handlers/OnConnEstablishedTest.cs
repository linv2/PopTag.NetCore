using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 OnConnEstablishedTest：C→S op 7 真实载荷解码、绑定玩家、回 7 包初始化序列。
public sealed class OnConnEstablishedTest
{
    // enter-channel.pcap stream1 真实 34B 载荷（去掉 2B opcode）：
    // userCount=1，name="ffdf"，userId=7215，reserved=0，8B 校验码，flag0=0/flag1=1，
    // 双频道 hash 0x12233322，tailFlag=1。
    private static readonly byte[] FullPayload = Payloads.Hex(
        "5B A5 6D F0 AE 35 F3 96 CA 4F BA 96 CA 53 95 00 00 00 00 71 B1 85 89 5A 5B 84 E9 60 B7 84 E9 60 B7 5B");

    [Fact]
    public void DecodeFullPacket()
    {
        Assert.Equal(34, FullPayload.Length);
        var request = Payloads.Parse<OnConnEstablishedRequest>(FullPayload);
        Assert.Equal(1, request.UserCount);
        var user = Assert.Single(request.Users);
        Assert.Equal("ffdf", user.Name);
        Assert.Equal(7215, user.UserId);
        Assert.Equal(0, user.Reserved);
        Assert.Equal(0, request.Flag0);
        Assert.Equal(1, request.Flag1);
        Assert.Equal(0x12233322, request.ChannelHash1);
        Assert.Equal(0x12233322, request.ChannelHash2);
        Assert.Equal(1, request.TailFlag);
    }

    [Fact]
    public void HandlerBindsPlayerAndSendsInitSequence()
    {
        using var ctx = new HandlerTestContext();
        var session = new BnbEmu.Server.Networking.TestClientSession(ctx.Game);
        ctx.Game.RegisterSession(session);

        new OnConnEstablishedHandler(ctx.Game).Handle(
            session, Payloads.Parse<OnConnEstablishedRequest>(FullPayload));

        Assert.Equal(7215, session.PlayerId!.Value);
        var profile = ctx.ProfileOf(session);
        Assert.Equal(7215, profile.UserId);
        Assert.Equal("ffdf", profile.CharName);
        Assert.Equal(11, session.Stage);
        Assert.Equal(
            new[]
            {
                typeof(PermissionInfoPacket),
                typeof(ChannelsStatePacket),
                typeof(ChannelsGameStatePacket),
                typeof(ChangeStagePacket),
                typeof(UserDynamicInfoValuePacket),
                typeof(RoomListPacket),
                typeof(WelcomeNoticePacket),
            },
            session.SentPackets.Select(p => p.GetType()));
    }

    [Fact]
    public void ShortPacketDoesNotThrow()
    {
        using var ctx = new HandlerTestContext();
        var session = new BnbEmu.Server.Networking.TestClientSession(ctx.Game);
        var payload = Payloads.Hex("5B A5 6D F0 AE 35 F3 96 CA 4F BA");

        new OnConnEstablishedHandler(ctx.Game).Handle(
            session, Payloads.Parse<OnConnEstablishedRequest>(payload));

        Assert.Equal(7215, session.PlayerId!.Value);
        Assert.Equal("ffdf", ctx.ProfileOf(session).CharName);
    }
}
