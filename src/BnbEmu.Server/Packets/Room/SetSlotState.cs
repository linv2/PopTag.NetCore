using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 107：槽位状态同步。E1(SlotId) + 3B 原始槽位元数据（未经变换直写，
// 与 op 102 的 ssdEncode 形态不同）+ E1Bool(是否客户端 AI) + AI 时 E2(等级)。
public sealed record SetSlotStatePacket(
    int SlotId,
    SlotMeta Slot,
    int? ClientAiLevel = null) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId);
        writer.WriteRawBytes(Slot.ToRawBytes());
        writer.WriteBoolean(ClientAiLevel is not null);
        if (ClientAiLevel is { } level)
        {
            writer.WriteUInt16(level);
        }
    }
}
