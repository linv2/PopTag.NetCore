using BnbEmu.Server.Game;
using BnbEmu.Server.Handlers.Lobby;
using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 JoinRoomReqTest / JoinFreeSessionReqTest / LobbyRoomSyncTest / RoomListTest
// 中 handler 相关用例：建房广播、入座、错密/未知房拒绝、快速加入。
// （op86/op87 黄金字节属 Packets 测试。）
public sealed class RoomFlowTest
{
    internal static byte[] CreatePayload(string name, string password = "") =>
        Payloads.Build(w =>
        {
            w.WriteCipherString(name);
            w.WriteCipherString(password);
            w.WriteByte(0);   // practice / AI 房
            w.WriteByte(1);   // 本地玩家数
            w.WriteByte(0);   // bomber
            w.WriteByte(15);  // practice session type
            w.WriteInt32(66); // rule id
        });

    internal static Room CreateRoom(HandlerTestContext ctx, TestClientSession host, string password = "")
    {
        ctx.Handle(new CreateSessionHandler(ctx.Game),
            host, Payloads.Parse<CreateSessionRequest>(CreatePayload("test_room", password)));
        var room = Assert.IsType<Room>(host.Room);
        Assert.Equal(12, host.Stage);
        return room;
    }

    [Fact]
    public void JoinPayloadLayoutMatchesCapturedBytes()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteUInt16(75);
            w.WriteInt32(10000);
            w.WriteCipherString("");
            w.WriteByte(1);
            w.WriteByte(4);
        });
        Assert.Equal("A52296CA7485A5695B5E", Convert.ToHexString(payload));
        var request = Payloads.Parse<JoinRoomRequest>(payload);
        Assert.Equal(75, request.RoomId);
        Assert.Equal(10000, request.Handle);
        Assert.Equal([4], request.Bombers);
    }

    [Fact]
    public void JoiningPlayerIsSeatedAndBothReceiveRoomState()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99101, "join_host");
        var guest = ctx.NewSession(99102, "join_guest");
        host.Stage = 11;
        guest.Stage = 11;
        var room = CreateRoom(ctx, host);
        host.ClearSent();
        guest.ClearSent();

        ctx.Handle(new JoinRoomHandler(ctx.Game),
            guest, new JoinRoomRequest(room.SessionId, host.PlayerId!.Value, "", [4]));

        HandlerTestContext.WaitUntil(
            () => guest.SentPackets.Any(p => p is EnterSessionResultPacket), "guest 入座回应");
        var result = guest.SentPackets.OfType<EnterSessionResultPacket>().First();
        Assert.Equal(0, result.Result);
        Assert.Same(room, guest.Room);
        Assert.Contains(room.Slots, s => s.HumanUserId == 99102);
    }

    [Fact]
    public void WrongPasswordRejectedWithoutChangingRoomState()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99201, "pw_host");
        var guest = ctx.NewSession(99202, "pw_guest");
        var room = CreateRoom(ctx, host, password: "secret");
        guest.ClearSent();

        ctx.Handle(new JoinRoomHandler(ctx.Game),
            guest, new JoinRoomRequest(room.SessionId, host.PlayerId!.Value, "wrong", [4]));

        HandlerTestContext.WaitUntil(
            () => guest.SentPackets.Any(p => p is EnterSessionResultPacket), "错密拒绝");
        var result = guest.SentPackets.OfType<EnterSessionResultPacket>().First();
        Assert.Equal(SessionEnterResult.WrongPassword, result.Result);
        Assert.DoesNotContain(room.Slots, s => s.HumanUserId == 99202);
    }

    [Fact]
    public void UnknownRoomIdRejected()
    {
        using var ctx = new HandlerTestContext();
        var guest = ctx.NewSession(99301, "no_room_guest");

        ctx.Handle(new JoinRoomHandler(ctx.Game),
            guest, new JoinRoomRequest(4242, 10000, "", [4]));

        var result = Assert.IsType<EnterSessionResultPacket>(
            guest.SentPackets.Last(p => p is EnterSessionResultPacket));
        Assert.NotEqual(0, result.Result);
    }

    [Fact]
    public void JoinFreePayloadLayoutMatchesCapturedBytes()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteByte(1);
            w.WriteByte(4);
            w.WriteUInt16(100); // filter1（原版 E2，抓包 A5 0D）
            w.WriteUInt16(0);   // filter2（原版 E2，抓包 A5 69）
        });
        Assert.Equal("5B5EA50DA569", Convert.ToHexString(payload));
        var request = Payloads.Parse<JoinFreeSessionRequest>(payload);
        Assert.Equal([4], request.Bombers);
        Assert.Equal(100, request.Filter1);
        Assert.Equal(0, request.Filter2);
    }

    [Fact]
    public void QuickJoinWithoutRoomReturnsCantFindAndCreatesNothing()
    {
        using var ctx = new HandlerTestContext();
        var solo = ctx.NewSession(99401, "quick_solo");

        ctx.Handle(new JoinFreeSessionHandler(ctx.Game),
            solo, new JoinFreeSessionRequest([4], 0, 0));

        var result = Assert.IsType<JoinFreeSessionResultPacket>(
            solo.SentPackets.Last(p => p is JoinFreeSessionResultPacket));
        Assert.Equal(JoinFreeSessionResultPacket.NoRoom, result.Result);
        Assert.Empty(ctx.Game.AllRooms());
    }

    [Fact]
    public void QuickJoinReusesExistingRoom()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99411, "quick_host");
        var guest = ctx.NewSession(99412, "quick_guest");
        var room = CreateRoom(ctx, host);
        guest.ClearSent();

        ctx.Handle(new JoinFreeSessionHandler(ctx.Game),
            guest, new JoinFreeSessionRequest([4], 0, 0));

        HandlerTestContext.WaitUntil(
            () => ReferenceEquals(guest.Room, room), "快速加入入座");
        Assert.Contains(room.Slots, s => s.HumanUserId == 99412);
    }

    [Fact]
    public void RoomCreationBroadcastToOtherLobbyPlayers()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99501, "sync_host");
        var watcher = ctx.NewSession(99502, "sync_watcher");
        host.Stage = 11;
        watcher.Stage = 11;
        watcher.ClearSent();

        CreateRoom(ctx, host);

        Assert.Contains(watcher.SentPackets, p => p is RoomListUpdatePacket);
    }

    [Fact]
    public void NewLobbyPlayerReceivesFullRoomList()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99511, "list_host");
        CreateRoom(ctx, host);
        var newcomer = ctx.NewSession(99512, "list_new");

        ctx.Handle(new BnbEmu.Server.Handlers.JoinSessionHandler(ctx.Game),
            newcomer, new BnbEmu.Server.Handlers.JoinSessionRequest());

        var list = newcomer.SentPackets.OfType<RoomListPacket>().First();
        Assert.NotEmpty(list.Rooms);
    }
}
