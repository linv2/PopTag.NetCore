using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// 一个本机玩家槽的情侣状态：State 0 无伴侣/1 正常/2 解除/4 特殊分支；
// Level 1..6（仅 State!=0 下发）；Anniversary 周年礼档位（非 0 跟祝福串）。
public sealed record CoupleSlot(
    int State = 0,
    int Level = 0,
    string PartnerName = "",
    int Anniversary = 0,
    string AnniversaryMessage = "");

// S→C op 247：情侣状态全量同步（CCoupleManager，客户端先清空 2 槽再重填，
// 每次进频道/进房必须重发）。E1(count<=2) + 每槽 E1(State)
// + State!=0 时 E1(Level 夹 1..6)+EncodeCipherStr(PartnerName)
// + E2(Anniversary) + 非 0 时 EncodeCipherStr(祝福语)。
// 默认空状态与抓包逐字节一致。
public sealed record CoupleStateSyncPacket(IReadOnlyList<CoupleSlot>? Slots = null) : OutboundPacket
{
    public const int MaxSlots = 2;
    public const int MaxLevel = 6;

    public IReadOnlyList<CoupleSlot> Slots { get; init; } = Validate(Slots);

    private static IReadOnlyList<CoupleSlot> Validate(IReadOnlyList<CoupleSlot>? slots)
    {
        slots ??= new[] { new CoupleSlot() };
        if (slots.Count > MaxSlots)
        {
            throw new ArgumentException(
                $"CCoupleManager 只有 {MaxSlots} 个本机玩家槽，count={slots.Count} 会写越界", nameof(slots));
        }

        return slots.ToArray();
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Slots.Count);
        foreach (var slot in Slots)
        {
            writer.WriteByte(slot.State);
            if (slot.State != 0)
            {
                writer.WriteByte(Math.Clamp(slot.Level, 1, MaxLevel));
                writer.WriteCipherString(slot.PartnerName);
            }

            writer.WriteUInt16(slot.Anniversary);
            if (slot.Anniversary != 0)
            {
                writer.WriteCipherString(slot.AnniversaryMessage);
            }
        }
    }
}
