using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 160：复活指定槽位（处理 0x55345D，置活+复活动作+公告文案），包体 E1(SlotId)。
public sealed record ReviveBomberPacket(int SlotId = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(SlotId);
}
