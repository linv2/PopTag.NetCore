using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 110：开/关槽位回显，包体 E1(SlotIdx)。
public sealed record DoOpenCloseSlotPacket(int SlotIdx) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(SlotIdx);
}
