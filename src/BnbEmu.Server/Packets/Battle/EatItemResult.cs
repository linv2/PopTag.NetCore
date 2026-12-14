using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 143：拾取道具结果（处理 0x0054BE87）。
// E1(SlotId) + E1(GridXOrItemId) + E1(GridYOrItemType) + E2(ItemSeq) + E1(ItemType)
// + 14B 尾（E1(1)+E1(0)+E4(10)+E4(0)+E4(0)）：金币袋分类客户端继续读尾部
// （unk1/unk2/LucciDelta/Total1/Total2），普通道具不读，附带对所有道具安全兼容。
// TODO 尾部字段语义待确认，现保持原版常数。
public sealed record EatItemResultPacket(
    int SlotId, int GridXOrItemId, int GridYOrItemType, int ItemSeq = 0, int ItemType = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId);
        writer.WriteByte(GridXOrItemId);
        writer.WriteByte(GridYOrItemType);
        writer.WriteUInt16(ItemSeq);
        writer.WriteByte(ItemType);
        writer.WriteByte(1);
        writer.WriteByte(0);
        writer.WriteInt32(10);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
    }
}
