using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 294：商城购买后的背包/槽位同步上报。客户端收到 op 202 成功后发出，
// 线上只有 E1(本地玩家索引) 1 字节；纯通知，不需要回包。宽容读取，附加负载只记字节数。
public sealed record ShopInvenSyncRequest(int PlayerIndex, int ExtraBytes)
    : IInboundPacket<ShopInvenSyncRequest>
{
    public static ShopInvenSyncRequest Parse(ref PacketReader reader)
    {
        var playerIndex = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        return new ShopInvenSyncRequest(playerIndex, reader.Remaining);
    }
}

public sealed class ShopInvenSyncHandler(GameContext game, ILogger<ShopInvenSyncHandler>? logger = null)
    : IPacketHandler<ShopInvenSyncRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ShopInvenSyncHandler>.Instance;

    public void Handle(ClientSession session, ShopInvenSyncRequest request)
    {
        _ = game;
        _logger.LogDebug(
            "[ShopInvenSyncReq] op294 商城背包同步上报 player={PlayerIndex} 附加负载={ExtraBytes}B",
            request.PlayerIndex, request.ExtraBytes);
    }
}
