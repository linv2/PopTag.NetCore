using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 258：商城 packagemap.ini 缓存版本同步/请求（空载荷）。
// 客户端比对本地缓存版本与服务器下发版本，缺失/不一致时自动发出；
// 服务器回应 S→C op 66 ShopPackageMap（套装映射表）。
public sealed record ShopPackageMapRequest : IInboundPacket<ShopPackageMapRequest>
{
    public static ShopPackageMapRequest Parse(ref PacketReader reader) => new();
}

public sealed class ShopPackageMapHandler(GameContext game) : IPacketHandler<ShopPackageMapRequest>
{
    public void Handle(ClientSession session, ShopPackageMapRequest request)
    {
        _ = game;
        session.Send(new ShopPackageMapPacket(Entries: ShopPackageData.MapEntries));
    }
}
