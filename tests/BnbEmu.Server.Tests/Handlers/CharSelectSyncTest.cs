using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Handlers.User;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.User;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 CharSelectSyncTest 中 handler 相关用例：op73 房间外同步角色、
// Marid 进阶形态、进频道 op20/op60 带当前角色。
public sealed class CharSelectSyncTest
{
    [Fact]
    public void Op73SyncsUserBomberOutsideRoom()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(94001, "char_t1");

        new UserInfoHandler(ctx.Game).Handle(
            session, new UserInfoRequest([(int)CharacterType.Boz]));

        // 原版 op73 只写档案 Bomber、不回任何包（回 op73 名片会误弹资料界面）。
        Assert.Equal((int)CharacterType.Boz, ctx.ProfileOf(session).Bomber);
        Assert.Empty(session.SentPackets);
    }

    [Fact]
    public void MaridMapsToAdvancedForm()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(94002, "char_t2");
        // 装备蓝妹妹进阶卡 2082 后选 Marid，应映射到进阶形态。
        ctx.Players.PurchaseItem(session.PlayerId!.Value, 2082, price: 0);
        ctx.Players.ApplyEquipChange(
            session.PlayerId!.Value, [new EquipChangeEntry(StarterKit.CharDecoCompositeSlot, 2082)]);

        new UserInfoHandler(ctx.Game).Handle(
            session, new UserInfoRequest([(int)CharacterType.Marid]));

        var expected = CharacterRules.ResolveEffectiveBomber(
            (int)CharacterType.Marid, ctx.ProfileOf(session));
        Assert.Equal(expected, ctx.ProfileOf(session).Bomber);
        Assert.NotEqual((int)CharacterType.Marid, expected);
    }

    [Fact]
    public void JoinSessionSyncsSelectedCharacterViaOp20AndOp60()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(94003, "char_join");
        ctx.Players.SelectBomber(session.PlayerId!.Value, (int)CharacterType.Boz);

        new JoinSessionHandler(ctx.Game).Handle(session, new JoinSessionRequest());

        var dynamic = session.SentPackets.OfType<UserDynamicInfoPacket>().Last();
        Assert.Equal((int)CharacterType.Boz, dynamic.Bomber);
        Assert.Contains(session.SentPackets, p => p is ItemDefPacket);
        // 名册与系统公告也在进频道序列里。
        Assert.Contains(session.SentPackets, p => p is ChatSystemNoticePacket);
    }
}
