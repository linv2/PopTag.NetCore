using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 65：商城目录（进频道握手推送）。实体快照 Data.ShopCatalogData 生成的块字节；
// 也可传条目表在构造时编码（null 等价缓存块）。
public sealed record ShopCatalogPacket(byte[]? Blob = null) : OutboundPacket
{
    public byte[] Blob { get; init; } = (Blob ?? ShopCatalogData.CachedBlob).ToArray();

    public static ShopCatalogPacket FromDomain(IReadOnlyList<ShopItemEntry>? items = null) =>
        new(items is null ? ShopCatalogData.CachedBlob : ShopCatalogData.Encode(items));

    public override string ToString() => $"ShopCatalogPacket {{ Blob = <{Blob.Length}B> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(Blob.Length);
        writer.WriteRawBytes(Blob);
    }
}
