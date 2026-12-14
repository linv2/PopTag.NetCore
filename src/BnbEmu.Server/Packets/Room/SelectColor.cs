using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 104：切换队伍/颜色广播回显（答 C→S op 86，缺此包等待锁不清房间卡死）。
// 练习房 1B：E1((Slot<<4)|Color)；普通房 handler 连读 3B，Extended=true 发完整形式
// （+E1(SlotAttr)+E1((SecondSlot<<4)|SecondAttr)，SecondSlot=0xF 跳过第二槽）。
public sealed record SelectColorPacket(
    int Slot,
    int Color,
    bool Extended = false,
    int SlotAttr = 0,
    int SecondSlot = 0xF,
    int SecondAttr = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(((Slot & 0x0F) << 4) | (Color & 0x0F));
        if (Extended)
        {
            writer.WriteByte(SlotAttr);
            writer.WriteByte(((SecondSlot & 0x0F) << 4) | (SecondAttr & 0x0F));
        }
    }
}
