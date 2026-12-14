using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// 进练习房回应链逐槽包（tst.pcap 真实字节公式）：先 [108, 106×8]，
// 再每槽 [114, 104, 105]，槽 0..6 再各带 op 103。

// S→C op 106：单槽状态 E1((Slot<<4)|State)。
public sealed record PracticeSlotReadyPacket(int Slot, int State = 2) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) =>
        writer.WriteByte((Slot << 4) | (State & 0x0F));
}

// S→C op 104 练习房变体：槽位颜色/队伍 E1((Slot<<4)|Color)，槽 0 色 0、其余 8。
public sealed record SetSlotColorPacket(int Slot, int? Color = null) : OutboundPacket
{
    public int? Color { get; init; } = Color ?? (Slot == 0 ? 0 : 8);

    public override void Write(ref PacketWriter writer) =>
        writer.WriteByte(((Slot & 0x0F) << 4) | (Color!.Value & 0x0F));
}

// S→C op 105 练习房变体：E1(Slot)+E1(Bomber 真实角色 id)。
public sealed record PracticeSetPlayerPacket(int Slot, int Bomber) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Slot);
        writer.WriteByte(Bomber);
    }
}

// S→C op 114：槽位角色预览/表情动作同步 E1(Slot)+E1(Bomber)+E1(Bomber)+E1(0)+E2(0)。
public sealed record SetSlotFanfarePacket(int Slot, int Bomber = 5) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Slot);
        writer.WriteByte(Bomber);
        writer.WriteByte(Bomber);
        writer.WriteByte(0);
        writer.WriteUInt16(0);
    }
}

// S→C op 103：设置/移除槽位客户端 AI。E2(Slot)+E1Bool(IsAi)+E2(RefSlot)+E2(AiLevel 0..4 绝对档)；
// RefSlot 超 0..7 客户端提前返回会卡等待锁，故统一夹取；IsAi=false 时后两字段归零。
public sealed record PracticeSetSlotAiPacket(
    int Slot,
    bool IsAi = true,
    int? RefSlot = null,
    int AiLevel = 1) : OutboundPacket
{
    public int? RefSlot { get; init; } = RefSlot ?? Slot;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Slot);
        writer.WriteBoolean(IsAi);
        if (IsAi)
        {
            writer.WriteUInt16(Math.Clamp(RefSlot!.Value, 0, 7));
            writer.WriteUInt16(Math.Clamp(AiLevel, 0, 4));
        }
        else
        {
            writer.WriteUInt16(0);
            writer.WriteUInt16(0);
        }
    }
}
