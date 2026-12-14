using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 276：商城目录请求。客户端本地 fxstock.ini 版本不匹配或缺失时发出，
// 服务端回应 S→C op 65 ShopCatalog；正常情况只在首次登录/目录变更后出现一次。
public sealed record ShopCatalogRequest : IInboundPacket<ShopCatalogRequest>
{
    public static ShopCatalogRequest Parse(ref PacketReader reader) => new();
}

public sealed class ShopCatalogHandler(GameContext game, ILogger<ShopCatalogHandler>? logger = null)
    : IPacketHandler<ShopCatalogRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ShopCatalogHandler>.Instance;

    public void Handle(ClientSession session, ShopCatalogRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[ShopCatalogReq] 客户端商城缓存未命中，重发 op 65 ({Size} B)", ShopCatalogData.CachedBlob.Length);
        session.Send(new ShopCatalogPacket());
    }
}
