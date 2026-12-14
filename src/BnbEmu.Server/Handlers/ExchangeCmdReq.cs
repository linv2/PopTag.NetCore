using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 363：交易/交换 UI 命令包（组包点 0x5EA3FD，同函数有 "SureToAskExchange"）。
// payload = E1(标志 0/1) + EncodeStr(字符串)；具体业务含义（发起交换/确认/取消）未钉死，
// 静默消费只记 debug 日志，等实现交易市场时再补业务逻辑。
// 字符串编码（普通串还是 cipher 变体）未核实，只记字节数不解码，免得审计日志出现乱码误导判断。
public sealed record ExchangeCmdRequest(int Flag, int StringBytes) : IInboundPacket<ExchangeCmdRequest>
{
    public static ExchangeCmdRequest Parse(ref PacketReader reader)
    {
        var flag = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        return new ExchangeCmdRequest(flag, reader.Remaining);
    }
}

public sealed class ExchangeCmdHandler(GameContext game, ILogger<ExchangeCmdHandler>? logger = null)
    : IPacketHandler<ExchangeCmdRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ExchangeCmdHandler>.Instance;

    public void Handle(ClientSession session, ExchangeCmdRequest request)
    {
        _ = game;
        _logger.LogDebug(
            "[ExchangeCmd] op363 交易 UI 命令 flag={Flag} strBytes={StringBytes} from={Remote} playerId={PlayerId}",
            request.Flag, request.StringBytes, session.RemoteEndPoint, session.PlayerId);
    }
}
