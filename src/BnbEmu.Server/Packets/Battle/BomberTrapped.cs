using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 156 变体：角色被困（CA.exe 0x54987D，与 DrillResult 同 opcode，yaml 无此名，
// 注册时显式映射 DrillResult）。包体 3B：E1(TrapType) + E1(SlotId) + E1(Flags)。
public sealed record BomberTrappedPacket(int SlotId, int TrapType = 0, int Flags = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(TrapType);
        writer.WriteByte(SlotId);
        writer.WriteByte(Flags);
    }
}
