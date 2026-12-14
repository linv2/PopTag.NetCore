using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 156：电钻打掉目标格方块广播（处理 0x0054987D，是全 exe 唯一能从封包销毁任意格方块的分支）。
// E1(GridX 行) + E1(GridY 列) + E1((SlotId<<4)|(Action&0xF))；与 C→S op 124 同构原样回放，
// Action 低 4 位为朝向，客户端挑 35..38 电钻动作并连带销毁地面障碍。
public sealed record DrillResultPacket(int GridX, int GridY, int SlotId, int Action) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(GridX);
        writer.WriteByte(GridY);
        writer.WriteByte(((SlotId & 0x0F) << 4) | (Action & 0x0F));
    }
}
