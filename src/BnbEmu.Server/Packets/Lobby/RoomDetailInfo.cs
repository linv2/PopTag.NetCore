using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 房间详情占用槽位（null=空槽/AI 槽，只发 E1(0)）：PlayState 0 未开局/1 游戏中/2 已阵亡，Chief 1=房主。
public sealed record RoomDetailSlot(string Name, int Level = 1, int PlayState = 0, int Chief = 0);

// S→C op 85：房间详情回应（答 C→S op 67，弹详情对话框不切场景）。
// E1(Valid 非 0 有效，0 弹 NotValidRoomInfo 且只发 1 字节) + 8 槽
// (E1 有人 + E1(0) + EncodeCipherStr(Name) + E2(Level) + E1(PlayState) + E1(Chief))
// + E4(RemainMs 剩余时间)。
public sealed record RoomDetailInfoPacket(
    IReadOnlyList<RoomDetailSlot?> Slots,
    int Valid = 1,
    int RemainMs = 0) : OutboundPacket
{
    public IReadOnlyList<RoomDetailSlot?> Slots { get; init; } = Slots.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Valid);
        if (Valid == 0)
        {
            return;
        }

        for (var i = 0; i < DomainConstants.MaxSessionSlots; i++)
        {
            var slot = i < Slots.Count ? Slots[i] : null;
            writer.WriteByte(slot is null ? 0 : 1);
            if (slot is not null)
            {
                writer.WriteByte(0); // 真端无写入者恒 0
                writer.WriteCipherString(slot.Name);
                writer.WriteUInt16(slot.Level);
                writer.WriteByte(slot.PlayState);
                writer.WriteByte(slot.Chief);
            }
        }

        writer.WriteInt32(RemainMs);
    }
}
