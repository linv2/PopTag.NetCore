using BnbEmu.Server.Codec;
using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// 套装映射条目：PackageItemId 为套装自身商城 id（映射表 key），MemberItemId 为展开子商品 id。
// Data.ShopPackageData 依赖本类型（形状与原版 data class 一致）。
public sealed record PackageMapEntry(int PackageItemId, int MemberItemId);

// S→C op 66：商城套装映射表（packagemap.ini 缓存）。
// 包体 E4(块长)+SSD 块；体 = u16 条数 + N×(u32 套装 id + u32 子商品 id)。
// 空表校验和为 0，客户端每次进商城重发 op 258 再要本包，预期行为。
public sealed record ShopPackageMapPacket(IReadOnlyList<PackageMapEntry>? Entries = null) : OutboundPacket
{
    public IReadOnlyList<PackageMapEntry> Entries { get; init; } = Validate(Entries);

    private static IReadOnlyList<PackageMapEntry> Validate(IReadOnlyList<PackageMapEntry>? entries)
    {
        entries ??= Array.Empty<PackageMapEntry>();
        if (entries.Count > 0xFFFF)
        {
            throw new ArgumentException($"PackageMap 条数超出 u16 上限: {entries.Count}", nameof(entries));
        }

        return entries.ToArray();
    }

    public override void Write(ref PacketWriter writer)
    {
        var wire = SsdCodec.Encode(ShopPackageData.BuildBlock(Entries));
        writer.WriteInt32(wire.Length);
        writer.WriteRawBytes(wire);
    }
}
