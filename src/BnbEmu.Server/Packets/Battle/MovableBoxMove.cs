using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 142：可移动箱子位移广播（处理 0x0054A5F9，唯一移动箱子的实现）。
// E2(BoxSeq) + E1(GridX) + E1(GridY) + E1(TargetX) + E1(TargetY) + E1(SlotId)，
// 与 C→S op 109 同构；服务端须原样回放给所有人（含推箱者，客户端无本地预测），
// 源格坐标不符整包作废。
public sealed record MovableBoxMovePacket(
    int BoxSeq, int GridX, int GridY, int TargetX, int TargetY, int SlotId) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(BoxSeq);
        writer.WriteByte(GridX);
        writer.WriteByte(GridY);
        writer.WriteByte(TargetX);
        writer.WriteByte(TargetY);
        writer.WriteByte(SlotId);
    }
}
