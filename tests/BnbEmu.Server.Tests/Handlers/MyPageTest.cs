using BnbEmu.Server.Handlers.User;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 MyPageTest 中 handler 相关用例：op66 自/他名片触发、op73 只同步不回显、
// op288/op301 原版均空消费无回应。（名片包黄金字节属 Packets 测试。）
public sealed class MyPageTest
{
    [Fact]
    public void UserRestrictSelfSendsDynamicValueAndSelfCard()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92001, "mypage_self");
        // op66 自查 payload（原版结构）: 令牌串(自己名字) + E1(isMe=1) + E1(slotIndex)。
        var payload = Payloads.Build(w =>
        {
            w.WriteTokenString("mypage_self");
            w.WriteByte(1);
            w.WriteByte(0);
        });
        var request = Payloads.Parse<UserRestrictRequest>(payload);
        Assert.Equal("mypage_self", request.CharName);
        Assert.Equal(1, request.IsMe);
        Assert.Equal(0, request.SlotIndex);

        new UserRestrictHandler(ctx.Game).Handle(session, request);

        Assert.Equal(
            new[] { typeof(UserDynamicInfoValuePacket), typeof(UserInfoResultPacket) },
            session.SentPackets.Select(p => p.GetType()));
        var card = Assert.IsType<UserInfoResultPacket>(session.SentPackets[1]);
        Assert.True(card.IsSelf);
        Assert.Equal("mypage_self", card.CharacterName);
        Assert.Equal(Presence.InChannel, card.PresenceState);
    }

    [Fact]
    public void UserRestrictOtherSendsOtherCard()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92002, "viewer");
        ctx.NewSession(92003, "target_user");

        new UserRestrictHandler(ctx.Game).Handle(
            session, new UserRestrictRequest("target_user", 0, 0));

        var card = Assert.IsType<UserInfoResultPacket>(Assert.Single(session.SentPackets));
        Assert.False(card.IsSelf);
        Assert.Equal("target_user", card.CharacterName);
    }

    [Fact]
    public void UserInfoSyncDoesNotEchoCard()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92004, "syncer");
        var profile = ctx.ProfileOf(session);
        var bomber = profile.Bomber;

        // op73 角色同步：绝不能回 op73 名片（会误弹名片）。
        new UserInfoHandler(ctx.Game).Handle(
            session, new UserInfoRequest([bomber]));

        Assert.DoesNotContain(session.SentPackets, p => p is UserInfoResultPacket);
    }

    [Fact]
    public void SweetieAndMyPageRequestsAreConsumedSilently()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92005, "sweetie");

        // 原版 op288 伴侣系统未启用、op301 阶段通知，均空消费不下发。
        new SweetieInfoHandler(ctx.Game).Handle(session, new SweetieInfoRequest(""));
        Assert.Empty(session.SentPackets);

        new MyPageHandler(ctx.Game).Handle(session, new MyPageRequest());
        Assert.Empty(session.SentPackets);
    }
}
