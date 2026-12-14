using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 101：移出槽位玩家。E1(SlotId 高位须清) + E4(UserId) + E1(Banned 0 离开/1 踢出提示)。
public sealed record RemovePlayerPacket(int SlotId, int UserId, bool Banned = false) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId & 0x7F);
        writer.WriteInt32(UserId);
        writer.WriteByte(Banned ? 1 : 0);
    }
}
