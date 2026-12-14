using BnbEmu.Server.Game;
using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Packets.Room;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 SetPlayerReadyTest 中 handler 相关用例：房主取消准备解锁、
// 非房主 1B 切换准备标志。（op102 黄金字节属 Packets 测试。）
public sealed class SetPlayerReadyTest
{
    [Fact]
    public void ChiefUnreadyRepliedWithOp102()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99801, "ready_host");
        var room = RoomFlowTest.CreateRoom(ctx, host);
        host.ClearSent();

        // 抓包 op84 取消准备：E1(0) + E4(value)。
        var payload = Payloads.Build(w =>
        {
            w.WriteByte(0);
            w.WriteInt32(0);
        });
        ctx.Handle(new SetPlayerReadyHandler(ctx.Game),
            host, Payloads.Parse<SetPlayerReadyRequest>(payload));

        var result = host.SentPackets.OfType<SetPlayerReadyResultPacket>().First();
        Assert.Equal(room.ChiefSlotIndex(), result.SlotId);
    }

    [Fact]
    public void NonChiefOneByteReadyToggleUpdatesFlag()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99811, "ready_host2");
        var guest = ctx.NewSession(99812, "ready_guest");
        var room = RoomFlowTest.CreateRoom(ctx, host);
        ctx.Handle(new BnbEmu.Server.Handlers.Lobby.JoinRoomHandler(ctx.Game),
            guest, new BnbEmu.Server.Handlers.Lobby.JoinRoomRequest(room.SessionId, host.PlayerId!.Value, "", [4]));
        HandlerTestContext.WaitUntil(
            () => room.Slots.Any(s => s.HumanUserId == 99812), "guest 入座");
        var guestSlot = room.Slots.First(s => s.HumanUserId == 99812);
        var before = (guestSlot.State & SlotFlag.Ready) != 0;

        ctx.Handle(new SetPlayerReadyHandler(ctx.Game),
            guest, Payloads.Parse<SetPlayerReadyRequest>([0x5B]));

        var after = (guestSlot.State & SlotFlag.Ready) != 0;
        Assert.NotEqual(before, after);
    }
}
