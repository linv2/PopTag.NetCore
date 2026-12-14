using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 102：槽位准备/元数据同步（答 C→S op 84）。
// E1(SlotId) + 3B ssdEncode 槽位元数据 + E1(Attr)；本地槽且封闭位未翻转时清等待锁解锁按钮。
public sealed record SetPlayerReadyResultPacket(
    int SlotId = 0,
    SlotMeta? Slot = null,
    int Attr = 0) : OutboundPacket
{
    public SlotMeta Slot { get; init; } = Slot ?? new SlotMeta();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId);
        Slot.WriteEncoded(ref writer);
        writer.WriteByte(Attr);
    }
}
