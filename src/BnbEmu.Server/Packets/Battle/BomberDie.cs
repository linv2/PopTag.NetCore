using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 159：角色死亡（CA.exe 0x54C378），包体 E1(SlotId)。
public sealed record BomberDiePacket(int SlotId) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(SlotId);
}
