using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 297：登记本端会话密钥。body = 令牌串(4B 会话密钥) + E1(kind)，服务器从不回应。
// 密钥即 op 4/op 7/op 254 里那枚经角色名令牌变换的 4B 会话密钥；kind 恒 1 为切舞台成功后
// 逐会话登记 + 5 分钟周期保活，kind 恒 0 为 Nexon Messenger 应答版。
// 语义 = 「告诉服务器我这边持有的会话密钥是 X」，服务端无需回包也无需校验，只解析 + 调试日志。
// 防御式消费：残包不抛异常，读不到按空处理。密钥不落日志（只记长度与 kind）。
public sealed record RegisterSessionKeyRequest(byte[] Token, int Kind) : IInboundPacket<RegisterSessionKeyRequest>
{
    public static RegisterSessionKeyRequest Parse(ref PacketReader reader)
    {
        var token = reader.ReadTokenBytes();
        var kind = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        return new RegisterSessionKeyRequest(token, kind);
    }

    // 会话密钥脱敏。
    public override string ToString() => $"RegisterSessionKeyRequest {{ Token = <{Token.Length}B>, Kind = {Kind} }}";
}

public sealed class RegisterSessionKeyHandler(GameContext game, ILogger<RegisterSessionKeyHandler>? logger = null)
    : IPacketHandler<RegisterSessionKeyRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<RegisterSessionKeyHandler>.Instance;

    public void Handle(ClientSession session, RegisterSessionKeyRequest request)
    {
        if (game.Config.DebugMode)
        {
            var keyLength = request.Token.Length == 0 ? 0 : SsdCodec.DecodeName(request.Token).Length;
            _logger.LogDebug(
                "[RegisterSessionKey] keyLength={KeyLength} tokenBytes={TokenBytes} kind={Kind}",
                keyLength, request.Token.Length, request.Kind);
        }
    }
}
