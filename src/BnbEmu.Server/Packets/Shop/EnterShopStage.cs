using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 17：进入商城阶段（CStage case 17 → 0x004FB0BE，校验后 SetStage(14)）。
// 包体：E1(槽) + E1(天梯段位) + E4(天梯数值) + E4(Lucci) + E4(未知)
// + E4(ShopVersion 目录版) + E4(PackageMapVersion) + E4(StringTableVersion)
// + EncodeStr(空消息) + E4(0)；三版本号不一致客户端自动发请求拉取对应表。
public sealed record EnterShopStagePacket(
    int? ShopVersion = null,
    int Lucci = 0,
    int? PackageMapVersion = null,
    int? StringTableVersion = null) : OutboundPacket
{
    public int? ShopVersion { get; init; } = ShopVersion ?? ShopCatalogData.CatalogHash;
    public int? PackageMapVersion { get; init; } = PackageMapVersion ?? ShopPackageData.PackageMapHash;
    public int? StringTableVersion { get; init; } = StringTableVersion ?? ShopStringTablePacket.Hash;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteInt32(Lucci);
        writer.WriteInt32(0);
        writer.WriteInt32(ShopVersion!.Value);
        writer.WriteInt32(PackageMapVersion!.Value);
        writer.WriteInt32(StringTableVersion!.Value);
        writer.WriteString("");
        writer.WriteInt32(0);
    }
}
