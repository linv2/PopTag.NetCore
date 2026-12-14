using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 84：玩家准备/取消准备。发包点两种形态：E1(ready) + E4(u32)，或仅 E1(ready)；
// 尾部多余字节一律吃掉。发包后客户端立刻将等待锁置为 4 并禁用按钮，
// 服务端必须广播 S→C op 102 SetPlayerReadyResult 才可解锁。
// 房主位（FlagChief）在客户端约定下绝不保持 FlagReady。
public sealed record SetPlayerReadyRequest(bool Ready, int? Value, int TrailingBytes)
    : IInboundPacket<SetPlayerReadyRequest>
{
    public static SetPlayerReadyRequest Parse(ref PacketReader reader)
    {
        var ready = reader.ReadByte() != 0;
        int? value = reader.Remaining >= 4 ? reader.ReadInt32() : null;
        return new SetPlayerReadyRequest(ready, value, reader.Remaining);
    }
}

public sealed class SetPlayerReadyHandler(GameContext game) : IPacketHandler<SetPlayerReadyRequest>
{
    public void Handle(ClientSession session, SetPlayerReadyRequest request)
    {
        var room = HandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        var player = HandlerSupport.Player(game, session);
        var slotIdx = 0;
        if (player is not null)
        {
            for (var i = 0; i < room.Slots.Length; i++)
            {
                if (ReferenceEquals(room.Slots[i].HumanClient, session) ||
                    room.Slots[i].HumanUserId == player.UserId)
                {
                    slotIdx = i;
                    break;
                }
            }
        }

        var slot = room.Slots[slotIdx];
        var prevState = slot.State & 0xFF;
        slot.State = request.Ready && (prevState & SlotFlag.Chief) == 0
            ? prevState | SlotFlag.Ready
            : prevState & ~SlotFlag.Ready;

        HandlerSupport.BroadcastOrSend(
            room, session,
            new SetPlayerReadyResultPacket(SlotId: slotIdx, Slot: HandlerSupport.Meta(slot)));
        room.SyncLobby();
    }
}
