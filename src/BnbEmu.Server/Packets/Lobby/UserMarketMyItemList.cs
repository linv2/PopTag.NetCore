using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// S→C op 302：我的寄售物品列表，与 op 310 同构（见 MarketListEncoding）。
public sealed record UserMarketMyItemListPacket(IReadOnlyList<MarketItemEntry>? Items = null) : OutboundPacket
{
    public IReadOnlyList<MarketItemEntry> Items { get; init; } =
        Items?.ToArray() ?? new[] { MarketItemEntry.Empty };

    public override void Write(ref PacketWriter writer) => MarketListEncoding.Write(ref writer, Items);
}
