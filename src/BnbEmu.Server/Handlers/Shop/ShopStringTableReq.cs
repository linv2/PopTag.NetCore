using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 278：商城 stringtable.ini 缓存版本同步/请求（空载荷）。
// 客户端比对本地缓存版本与服务器下发版本，缺失/不一致时自动发出；
// 服务器回应 S→C op 204 ShopStringTable。
public sealed record ShopStringTableRequest : IInboundPacket<ShopStringTableRequest>
{
    public static ShopStringTableRequest Parse(ref PacketReader reader) => new();
}

public sealed class ShopStringTableHandler(GameContext game) : IPacketHandler<ShopStringTableRequest>
{
    public void Handle(ClientSession session, ShopStringTableRequest request)
    {
        _ = game;
        session.Send(new ShopStringTablePacket());
    }
}
