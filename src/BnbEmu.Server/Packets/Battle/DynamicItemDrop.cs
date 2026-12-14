using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 动态道具掉落条目：ItemSeq 为 CItemMan 动态池序号（600..999），Row/Col 落点（先行后列）。
public sealed record ItemDropEntry(int ItemSeq, int Row, int Col);

// S→C op 295：多件地面道具抛物线生成（金银岛金币等；处理 sub_548AF3）。
// E1(ItemId) + E2(SourceX) + E2(SourceY) + E1(count) + count×(E2(ItemSeq)+E1(Row)+E1(Col))；
// 起点坐标为 E2（与 C→S op 134 的 E4 不同）。ItemId 可为任意 ItemAttr 下标，不限金币。
public sealed record DynamicItemDropPacket(
    int ItemId, int SourceX, int SourceY, IReadOnlyList<ItemDropEntry> Drops) : OutboundPacket
{
    public IReadOnlyList<ItemDropEntry> Drops { get; init; } = Validate(Drops);

    private static IReadOnlyList<ItemDropEntry> Validate(IReadOnlyList<ItemDropEntry> drops)
    {
        if (drops.Count is < 1 or > 255)
        {
            throw new ArgumentException($"DynamicItemDrop count must be 1..255, got {drops.Count}", nameof(drops));
        }

        return drops.ToArray();
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(ItemId);
        writer.WriteUInt16(SourceX);
        writer.WriteUInt16(SourceY);
        writer.WriteByte(Drops.Count);
        foreach (var drop in Drops)
        {
            writer.WriteUInt16(drop.ItemSeq);
            writer.WriteByte(drop.Row);
            writer.WriteByte(drop.Col);
        }
    }
}
