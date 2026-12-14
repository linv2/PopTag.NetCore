using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 11：进频道请求（server = CCenterProcess::OnEnterChannel）。
// 4B 字段不是频道 hash，而是客户端本地「频道表缓存文件」channel2_%03d%s.ssd 的块校验和/版本号
// （与 op 55 上报 3 份 SSD 版本号是同一套「本地缓存版本 → 服务端按需下发」机制）。
// 模拟器忽略该值，每次都回 [11 ChannelsExtraInfo, 13 ChannelsState]（客户端会重写缓存文件）。
public sealed record EnterChannelRequest(int CacheChecksum) : IInboundPacket<EnterChannelRequest>
{
    public static EnterChannelRequest Parse(ref PacketReader reader) => new(reader.ReadInt32());
}

public sealed class EnterChannelHandler(GameContext game, ILogger<EnterChannelHandler>? logger = null)
    : IPacketHandler<EnterChannelRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<EnterChannelHandler>.Instance;

    public void Handle(ClientSession session, EnterChannelRequest request)
    {
        _logger.LogDebug("[EnterChannelReq] channel2 缓存校验和=0x{Checksum:X}", request.CacheChecksum);
        session.Send(ChannelsExtraInfoPacket.FromDomain(game.Config), ChannelsStatePacket.FromDomain(game.Config));
    }
}
