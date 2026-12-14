using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 261：商城目录版本校验与开关（进频道握手推送）。
// E1(EnableShop) + E4(CatalogVersion 压缩块校验和)；版本不一致客户端自动发 op 276 拉目录。
public sealed record ShopVersionPacket(bool EnableShop = true, int? CatalogVersion = null) : OutboundPacket
{
    public int? CatalogVersion { get; init; } = CatalogVersion ?? ShopCatalogData.CatalogHash;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(EnableShop ? 1 : 0);
        writer.WriteInt32(CatalogVersion!.Value);
    }
}
