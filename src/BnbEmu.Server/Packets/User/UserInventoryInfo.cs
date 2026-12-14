using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// 背包槽位条目（默认 10007 为背包等级卡，见 UserInventoryInfoPacket 说明）。
public sealed record InventorySlot(int ItemId = 10007, int Param1 = 0, int Param2 = 0);

// S→C op 413：背包全量槽位初始化（614B）。E1(Slot)+E4(Unk)+8B 签名模板+E1(条数)+N×12B。
// 默认 50 条 10007 不是 50 件物品而是背包等级：客户端逐条把等级 +1 钳到 50，
// 容量=8×等级。必须排在 op 198 之后（198 会把等级覆盖回 0），且 op 60 须先于本包。
public sealed record UserInventoryInfoPacket(
    int Slot = 0,
    int Unk = 0,
    byte[]? Signature = null,
    IReadOnlyList<InventorySlot>? Slots = null) : OutboundPacket
{
    // 抓包签名/时间戳模板 8B（cap/chan_s2c_op413_616B_0.bin），语义未钉死原样重放。
    public static readonly byte[] DefaultSignature =
        PacketEncoding.Hex("8895ae63d62cc491");

    public byte[] Signature { get; init; } =
        PacketEncoding.RequireLength(Signature ?? DefaultSignature, 8, nameof(Signature));

    public IReadOnlyList<InventorySlot> Slots { get; init; } =
        Slots?.ToArray() ?? Enumerable.Repeat(new InventorySlot(), 50).ToArray();

    public override string ToString() =>
        $"UserInventoryInfoPacket {{ Slot = {Slot}, Unk = {Unk}, Signature = <8B>, Slots = {Slots.Count} }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Slot);
        writer.WriteInt32(Unk);
        writer.WriteRawBytes(Signature);
        writer.WriteByte(Slots.Count);
        foreach (var slot in Slots)
        {
            writer.WriteInt32(slot.ItemId);
            writer.WriteInt32(slot.Param1);
            writer.WriteInt32(slot.Param2);
        }
    }
}
