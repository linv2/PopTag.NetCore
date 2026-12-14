using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 86：选颜色/队伍，载荷 1B = E1((slot<<4)|color)。
// 客户端发包成功后立即把等待锁置为 6，只有收到 S→C op 104 SelectColor 才会清零并重新启用队伍按钮；
// 旧实现回 op 108（实为 SelectMap），客户端不会解锁，表现为「点颜色没反应且之后一直点不动」。
public sealed record SelectColorRequest(int SlotIdx, int ColorIdx) : IInboundPacket<SelectColorRequest>
{
    public static SelectColorRequest Parse(ref PacketReader reader)
    {
        var data = reader.ReadByte();
        return new SelectColorRequest((data >> 4) & 0x0F, data & 0x0F);
    }
}

public sealed class SelectColorHandler(GameContext game) : IPacketHandler<SelectColorRequest>
{
    public void Handle(ClientSession session, SelectColorRequest request)
    {
        _ = game;
        var room = HandlerSupport.RoomOf(session);
        if (room is null || request.SlotIdx < 0 || request.SlotIdx >= room.Slots.Length)
        {
            return;
        }

        room.SetSlotColor(request.SlotIdx, request.ColorIdx, broadcast: false);
        HandlerSupport.BroadcastOrSend(
            room, session,
            new SelectColorPacket(
                Slot: request.SlotIdx, Color: request.ColorIdx, Extended: room.IsNormalPvp));
    }
}
