using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 270：激战模式 NPC 对话/策略事件回显（0x52D1EC），包体 E2(Slot)+E2(Event)+E2(Parameter)。
public sealed record NpcEventPacket(int Slot, int Event, int Parameter = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Slot);
        writer.WriteUInt16(Event);
        writer.WriteUInt16(Parameter);
    }
}

// S→C op 271：NPC 解锁级别下发（0x52D23F）；Index=0/UnlockLevel=2 时解锁 NPC 22/23。
public sealed record NpcAvailabilityPacket(int Index = 0, int UnlockLevel = 2) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Index);
        writer.WriteByte(UnlockLevel);
    }
}
