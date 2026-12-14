using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 173：一件道具带弧线落到指定格（处理 0x00548130）。
// E1(ItemType) + E2(ItemSeq 动态池 600..999) + E4(SourceX) + E4(SourceY) + E1(Row) + E1(Col)；
// SourceX/Y 皆 -1 为无飞行直落。落点非空时客户端静默丢弃，服务端须只在落点为空时发。
public sealed record DropItemWithArcPacket(
    int ItemType, int ItemSeq, int SourceX, int SourceY, int Row, int Col) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(ItemType);
        writer.WriteUInt16(ItemSeq);
        writer.WriteInt32(SourceX);
        writer.WriteInt32(SourceY);
        writer.WriteByte(Row);
        writer.WriteByte(Col);
    }
}
