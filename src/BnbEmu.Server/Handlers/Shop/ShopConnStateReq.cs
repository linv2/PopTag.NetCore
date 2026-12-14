using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 316：商城连线状态上报，payload = E1(state)（实测 0 = 空闲/已退出）。
// 纯通知，真实服务器不回包（客户端也不等待）；宽容读取，剩余不足按 -1。
public sealed record ShopConnStateRequest(int State) : IInboundPacket<ShopConnStateRequest>
{
    public static ShopConnStateRequest Parse(ref PacketReader reader) =>
        new(reader.Remaining >= 1 ? reader.ReadByte() : -1);
}

public sealed class ShopConnStateHandler(GameContext game, ILogger<ShopConnStateHandler>? logger = null)
    : IPacketHandler<ShopConnStateRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ShopConnStateHandler>.Instance;

    public void Handle(ClientSession session, ShopConnStateRequest request)
    {
        _ = game;
        _logger.LogDebug("[ShopConnStateReq] op316 商城连线状态上报 state={State}", request.State);
    }
}
