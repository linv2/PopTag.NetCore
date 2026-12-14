using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 317：商城连线就绪/状态同步确认，客户端收到 op 259 成功应答后构造空包发送，空消费。
public sealed record ShopSyncRequest : IInboundPacket<ShopSyncRequest>
{
    public static ShopSyncRequest Parse(ref PacketReader reader) => new();
}

public sealed class ShopSyncHandler(GameContext game) : IPacketHandler<ShopSyncRequest>
{
    public void Handle(ClientSession session, ShopSyncRequest request)
    {
        _ = game;
    }
}
