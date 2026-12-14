using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 个人交易市场/寄售条目：ItemId、Price、Name、Duration（到期）、Status 状态标志。
public sealed record MarketItemEntry(
    uint ItemId = 0,
    uint Price = 0,
    string Name = "",
    uint Duration = 0,
    ushort Status = 0)
{
    public static readonly MarketItemEntry Empty = new();

    internal void Write(ref PacketWriter writer)
    {
        writer.WriteInt32((int)ItemId);
        writer.WriteInt32((int)Price);
        writer.WriteString(Name);
        writer.WriteInt32((int)Duration);
        writer.WriteUInt16(Status);
    }
}

// 市场列表包体共用编码（op 310/302 同构）：E2(count) + N×条目；
// count=0 客户端弹「Item Not Found」，抓包空列表带 1 条全 0 占位。
internal static class MarketListEncoding
{
    public static void Write(ref PacketWriter writer, IReadOnlyList<MarketItemEntry> items)
    {
        writer.WriteUInt16(items.Count);
        foreach (var item in items)
        {
            item.Write(ref writer);
        }
    }
}

// S→C op 310：个人交易市场物品列表（CUserMarketStage::OnPacket 0x00631C78）。
public sealed record UserMarketItemListPacket(IReadOnlyList<MarketItemEntry>? Items = null) : OutboundPacket
{
    public IReadOnlyList<MarketItemEntry> Items { get; init; } =
        Items?.ToArray() ?? new[] { MarketItemEntry.Empty };

    public override void Write(ref PacketWriter writer) => MarketListEncoding.Write(ref writer, Items);
}
