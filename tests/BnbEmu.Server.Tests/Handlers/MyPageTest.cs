using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Handlers;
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
        // +0x2C 目标名供客户端 op288 回查 op223 装扮立绘，此前恒空故立绘空白。
        Assert.Equal("target_user", card.TargetNameForAvatar);
    }

    [Fact]
    public void SelfCardInRoomShowsRealRoomNumberAndName()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92011, "room_self");
        session.Room = new Room(ctx.Game) { SessionId = 42, Name = "测试房" };
        session.Stage = HandlerSupport.RoomStage;

        new UserRestrictHandler(ctx.Game).Handle(
            session, new UserRestrictRequest("room_self", 1, 0));

        var card = Assert.IsType<UserInfoResultPacket>(session.SentPackets[^1]);
        Assert.Equal(Presence.InChannel, card.PresenceState);
        Assert.Equal("PopTag-Forever", card.ChannelName);
        Assert.Equal(42, card.RoomIndex);
        Assert.Equal("测试房", card.RoomName);
    }

    [Fact]
    public void OtherCardOnlineInRoomShowsPresenceAndProfile()
    {
        using var ctx = new HandlerTestContext();
        var viewer = ctx.NewSession(92012, "viewer2");
        var target = ctx.NewSession(92013, "target_in_room");
        var profile = ctx.ProfileOf(target);
        profile.Level = 9;
        profile.Win = 3;
        profile.Lose = 1;
        target.Room = new Room(ctx.Game) { SessionId = 7, Name = "对战房" };
        target.Stage = HandlerSupport.RoomStage;

        new UserRestrictHandler(ctx.Game).Handle(
            viewer, new UserRestrictRequest("target_in_room", 0, 0));

        var card = Assert.IsType<UserInfoResultPacket>(Assert.Single(viewer.SentPackets));
        Assert.Equal(Presence.InChannel, card.PresenceState);
        Assert.Equal("PopTag-Forever", card.ChannelName);
        Assert.Equal(7, card.RoomIndex);
        Assert.Equal("对战房", card.RoomName);
        Assert.Equal(9, card.Level);
        Assert.Equal(3, card.Win);
        Assert.Equal(1, card.Lose);
    }

    [Fact]
    public void OtherCardInShopAndOfflineAndUnknown()
    {
        using var ctx = new HandlerTestContext();
        var viewer = ctx.NewSession(92014, "viewer3");
        var shopper = ctx.NewSession(92015, "shopper");
        shopper.Stage = HandlerSupport.ShopStage;
        // 只有档案、无在线会话 = 离线玩家。
        ctx.Players.BindConnection(92016, "offline_user");

        var handler = new UserRestrictHandler(ctx.Game);
        handler.Handle(viewer, new UserRestrictRequest("shopper", 0, 0));
        handler.Handle(viewer, new UserRestrictRequest("offline_user", 0, 0));
        handler.Handle(viewer, new UserRestrictRequest("no_such_user", 0, 0));

        var cards = viewer.SentPackets.Cast<UserInfoResultPacket>().ToArray();
        Assert.Equal(3, cards.Length);
        Assert.Equal(Presence.InShop, cards[0].PresenceState);
        Assert.Equal(Presence.NoRoom, cards[0].RoomIndex);

        Assert.Equal(Presence.NotLoggedIn, cards[1].PresenceState);
        Assert.Equal("", cards[1].ChannelName);
        Assert.Equal(Presence.NoRoom, cards[1].RoomIndex);

        // 查无此人：未登录 + 零值，不编造战绩/经验/装备。
        Assert.Equal(Presence.NotLoggedIn, cards[2].PresenceState);
        Assert.Equal(0, cards[2].Win);
        Assert.Equal(0, cards[2].Lose);
        Assert.Equal(0, cards[2].CurExp);
        Assert.Empty(cards[2].Equips);
    }

    [Fact]
    public void LocationQueryMatchesCardPresence()
    {
        using var ctx = new HandlerTestContext();
        var viewer = ctx.NewSession(92017, "viewer4");
        var target = ctx.NewSession(92018, "located_user");
        target.Room = new Room(ctx.Game) { SessionId = 15, Name = "定位房" };
        target.Stage = HandlerSupport.RoomStage;
        ctx.Players.BindConnection(92019, "offline_located");

        var handler = new UserInfoDetailHandler(ctx.Game);
        handler.Handle(viewer, new UserInfoDetailRequest("located_user", 0));
        handler.Handle(viewer, new UserInfoDetailRequest("offline_located", 0));
        handler.Handle(viewer, new UserInfoDetailRequest("ghost_user", 0));

        var results = viewer.SentPackets.Cast<UserLocationResultPacket>().ToArray();
        Assert.Equal(3, results.Length);
        Assert.True(results[0].Found);
        Assert.Equal(Presence.InChannel, results[0].PresenceState);
        Assert.Equal(15, results[0].RoomIndex);
        Assert.Equal("定位房", results[0].RoomName);

        Assert.True(results[1].Found);
        Assert.Equal(Presence.NotLoggedIn, results[1].PresenceState);
        Assert.Equal("", results[1].ChannelName);

        Assert.False(results[2].Found);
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
    public void ModifyInfoSavesNicknameAndMotto()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92021, "old_name");
        // op65 payload: E1(主人索引) Str(密码) Str(昵称) E1(性别1=女) Str(介绍)
        // E1(公开0=私密) Str(生日) Str(宣言A) E1(修改标志)。
        var payload = Payloads.Build(w =>
        {
            w.WriteByte(0);
            w.WriteCipherString("secretpw");
            w.WriteCipherString("new_name");
            w.WriteByte(1);
            w.WriteCipherString("hello motto");
            w.WriteByte(0);
            w.WriteCipherString("2000-01-01");
            w.WriteCipherString("solo notice");
            w.WriteByte(1);
        });
        var request = Payloads.Parse<MyInfoRequest>(payload);
        Assert.Equal("new_name", request.Nickname);
        Assert.Equal(1, request.Gender);
        Assert.Equal(0, request.ProfilePublicFlag);
        Assert.Equal("hello motto", request.Motto);

        new MyInfoHandler(ctx.Game).Handle(session, request);

        // 档案实例与按新名查找都应命中，旧名查不到（落库走同一仓储）。
        var profile = ctx.ProfileOf(session);
        Assert.Equal("new_name", profile.CharName);
        Assert.Equal(1, profile.Gender);
        Assert.False(profile.ProfilePublic);
        Assert.Equal("hello motto", profile.Motto);
        Assert.Equal("2000-01-01", profile.Birthday);
        Assert.Equal("solo notice", profile.CoupleNotice);
        Assert.Same(profile, ctx.Players.FindByCharName("new_name"));
        Assert.Null(ctx.Players.FindByCharName("old_name"));
    }

    [Fact]
    public void ModifyInfoRejectsDuplicateAndInvalidNickname()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92022, "keeper");
        ctx.NewSession(92023, "taken_name");
        var handler = new MyInfoHandler(ctx.Game);

        // 重名拒绝：昵称与签名整单不落库。
        handler.Handle(session, new MyInfoRequest(
            0, "", "taken_name", 0, "should not save", 0, "", "", 0, 0));
        var profile = ctx.ProfileOf(session);
        Assert.Equal("keeper", profile.CharName);
        Assert.NotEqual("should not save", profile.Motto);

        // 空昵称与超长昵称（客户端上限 12）同样拒绝。
        handler.Handle(session, new MyInfoRequest(
            0, "", "", 0, "x", 0, "", "", 0, 0));
        handler.Handle(session, new MyInfoRequest(
            0, "", "1234567890123", 0, "x", 0, "", "", 0, 0));
        Assert.Equal("keeper", profile.CharName);
    }

    [Fact]
    public void OtherCardCarriesEquippedAvatarItemId()
    {
        using var ctx = new HandlerTestContext();
        var viewer = ctx.NewSession(92031, "avatar_viewer");
        var target = ctx.NewSession(92032, "avatar_target");
        // 纸娃娃 cat19 物品穿戴在大类 5 子槽 0（复合槽位 120），
        // 他人名片头像靠名片包 AvatarItemId 字段画图，此前恒 0 故空白。
        const int avatarItemId = 956010001;
        ctx.Players.ApplyEquipChange(
            ctx.ProfileOf(target).UserId,
            [new EquipChangeEntry(EquipSlot: 5 * InventoryRules.EquipSlotsPerGroup, ItemId: avatarItemId)]);

        new UserRestrictHandler(ctx.Game).Handle(
            viewer, new UserRestrictRequest("avatar_target", 0, 0));

        var card = Assert.IsType<UserInfoResultPacket>(Assert.Single(viewer.SentPackets));
        Assert.Equal(avatarItemId, card.AvatarItemId);

        // 未穿戴纸娃娃的玩家头像字段为 0，不编造默认图。
        ctx.NewSession(92033, "no_avatar");
        new UserRestrictHandler(ctx.Game).Handle(
            viewer, new UserRestrictRequest("no_avatar", 0, 0));
        var bare = Assert.IsType<UserInfoResultPacket>(viewer.SentPackets[^1]);
        Assert.Equal(0, bare.AvatarItemId);
    }

    [Fact]
    public void ModifyInfoExtraSavesCoupleMessageAndCardRefillsGender()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(92041, "couple_user");
        var profile = ctx.ProfileOf(session);
        profile.Gender = 1;
        profile.ProfilePublic = false;
        profile.Birthday = "2001-02-03";
        profile.CoupleNotice = "notice a";

        // op291 payload: E1(主人索引) Str(宣言B明文串)。
        var payload = Payloads.Build(w =>
        {
            w.WriteByte(0);
            w.WriteString("couple message");
        });
        var request = Payloads.Parse<ModifyInfoExtraRequest>(payload);
        Assert.Equal("couple message", request.CoupleMessage);

        new ModifyInfoExtraHandler(ctx.Game).Handle(session, request);
        Assert.Equal("couple message", profile.CoupleMessage);

        // 名片回填性别（此前恒填 0，改性别重开名片恢复男）。
        new UserRestrictHandler(ctx.Game).Handle(
            session, new UserRestrictRequest("couple_user", 1, 0));
        var card = Assert.IsType<UserInfoResultPacket>(session.SentPackets[^1]);
        Assert.Equal(1, card.Gender);
        Assert.False(card.ProfilePublic);
        Assert.Equal("2001-02-03", card.Birthday);
        Assert.Equal("notice a", card.CoupleNotice);
        Assert.Equal("couple message", card.CoupleMessage);
    }

    [Fact]
    public void OtherAvatarRequestSendsDollPacket()
    {
        using var ctx = new HandlerTestContext();
        var viewer = ctx.NewSession(92005, "sweetie_viewer");
        var sweetie = ctx.NewSession(92006, "sweetie_target");
        var profile = ctx.ProfileOf(sweetie);
        profile.Bomber = 6;
        // 背景 cat10 穿大类 9 子槽 3、纸娃娃 cat19 穿大类 5 子槽 0。
        ctx.Players.ApplyEquipChange(
            profile.UserId,
            [
                new EquipChangeEntry(
                    EquipSlot: 9 * InventoryRules.EquipSlotsPerGroup + 3, ItemId: 2282),
                new EquipChangeEntry(
                    EquipSlot: 5 * InventoryRules.EquipSlotsPerGroup, ItemId: 956010001),
            ]);

        // op288 按目标名查询，回 op223 本人立绘：背景槽 0 皮肤 1、角色 6、纸娃娃清单。
        new SweetieInfoHandler(ctx.Game).Handle(viewer, new SweetieInfoRequest("sweetie_target"));
        var doll = Assert.IsType<OtherUserAvatarPacket>(Assert.Single(viewer.SentPackets));
        Assert.Equal(new[] { new AvatarDecoEntry(0, 1) }, doll.Decos);
        Assert.Equal(6, doll.BomberId);
        Assert.Equal(new[] { 956010001 }, doll.AvatarItemIds);
        Assert.Equal(doll.AvatarItemIds, doll.AvatarItemIds2);

        // 空名/查无此人不回包，立绘区保持空白不崩。
        new SweetieInfoHandler(ctx.Game).Handle(viewer, new SweetieInfoRequest(""));
        new SweetieInfoHandler(ctx.Game).Handle(viewer, new SweetieInfoRequest("nobody"));
        Assert.Single(viewer.SentPackets);

        // op301 阶段通知空消费不下发。
        new MyPageHandler(ctx.Game).Handle(viewer, new MyPageRequest());
        Assert.Single(viewer.SentPackets);
    }
}
