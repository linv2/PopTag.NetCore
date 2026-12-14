using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// op 172 单条空投参数：一条一件道具，客户端逐条落地。
// DropRow 第一条同时是飞机起飞高度（40*row-40）；DropCol 飞机 X 越过 40*col 时抛下。
public sealed record MapEventEntry(int ItemType = 0, int ItemSeq = 0, int DropRow = 0, int DropCol = 0);

// S→C op 172：地图事件（空投飞机）时间轴同步，飞机的唯一开关也是落物载体。
// E2(SessionA 槽号) + E2(ThemeId) + E1(EventId 抓包恒 1) + E4(TimeMs) + E1(count)
// + count×(E1 ItemType + E2 ItemSeq + E1 DropRow + E1 DropCol)；
// 两会话字段校验不过整包静默丢弃（与 C→S op 132 前两栏同源，可整房广播）；
// TimeMs 必须与 op 136 ClockBaseMs 同基准（发 ClockBaseMs + 已进行毫秒）。
public sealed record MapEventSyncPacket(
    int SessionA,
    int ThemeId,
    int EventId,
    int TimeMs,
    IReadOnlyList<MapEventEntry>? Entries = null) : OutboundPacket
{
    public IReadOnlyList<MapEventEntry> Entries { get; init; } =
        Entries?.ToArray() ?? Array.Empty<MapEventEntry>();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(SessionA);
        writer.WriteUInt16(ThemeId);
        writer.WriteByte(EventId);
        writer.WriteInt32(TimeMs);
        writer.WriteByte(Entries.Count);
        foreach (var entry in Entries)
        {
            writer.WriteByte(entry.ItemType);
            writer.WriteUInt16(entry.ItemSeq);
            writer.WriteByte(entry.DropRow);
            writer.WriteByte(entry.DropCol);
        }
    }
}
