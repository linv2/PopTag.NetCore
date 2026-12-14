using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 空投池条目：ItemType 为 ItemAttr 记录下标，Weight 为权重（客户端重复 Weight 次展开到 100 槽池）。
// Data.AirplaneItemTable 依赖本类型（形状与原版 data class 一致）。
public sealed record AirplaneItemWeight(int ItemType, int Weight);

// S→C op 175：飞机空投道具配置表+投弹时间轴（处理 0x0054D0A6）。
// E4(FirstDropMs) + E4(IntervalMs) + E1(MissionPercent) + E1(count) + count×(E1(ItemType)+E1(Weight))；
// 前两字段是时间轴不是概率：小于 1000 客户端当秒乘 1000，任一为 0 永不投弹，
// 不发本包等价两者皆 0。MissionPercent 仅特殊模式触发本地列表，普通房原样下发不触发。
public sealed record DynamicItemTablePacket(
    int FirstDropMs, int IntervalMs, int MissionPercent,
    IReadOnlyList<AirplaneItemWeight> Entries) : OutboundPacket
{
    public IReadOnlyList<AirplaneItemWeight> Entries { get; init; } = Entries.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(FirstDropMs);
        writer.WriteInt32(IntervalMs);
        writer.WriteByte(MissionPercent);
        writer.WriteByte(Entries.Count);
        foreach (var entry in Entries)
        {
            writer.WriteByte(entry.ItemType);
            writer.WriteByte(entry.Weight);
        }
    }
}
