using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 102 / 103 / 105 审计消费。名字是 opcode_recv.yaml 旧表沿袭，语义未经 EN v18 证实，
// 保留名字只为避免与上游表分叉；S→C 同号包与这三包无关，无已证实的回应/广播格式。
// - op 102（旧名 SetGameTypeNormalReq）：payload E1(a) E1(b)，像舞台退出/角色流程收尾，
//   无房主判断、无房间上下文，不改 Room 模式字段。
// - op 103（旧名 SetGameTypeModReq）：payload E2(x) E4(y) E1(idx 0..3)，4 选 1 UI 控件点击。
// - op 105（旧名 RespondToBanPlayerReq）：空体，组包函数在 EN v18 无调用者，是死代码；
//   若真机出现即推翻死代码结论，故记 WARN 抓住它。
// 三者均为宽容读取（剩余不足按 -1），尾部字节只记数不解析。
public sealed record SetGameTypeNormalRequest(int A, int B, int RemainingBytes)
    : IInboundPacket<SetGameTypeNormalRequest>
{
    public static SetGameTypeNormalRequest Parse(ref PacketReader reader)
    {
        var a = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        var b = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        return new SetGameTypeNormalRequest(a, b, reader.Remaining);
    }
}

public sealed class SetGameTypeNormalHandler(GameContext game, ILogger<SetGameTypeNormalHandler>? logger = null)
    : IPacketHandler<SetGameTypeNormalRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<SetGameTypeNormalHandler>.Instance;

    public void Handle(ClientSession session, SetGameTypeNormalRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[op102] 审计 a={A} b={B} stage={Stage} 剩余={Remaining}B from={Remote} playerId={PlayerId}" +
            "（语义未钉死，未改房间状态）",
            request.A, request.B, session.Stage, request.RemainingBytes,
            session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record SetGameTypeModRequest(int X, int Y, int Index, int RemainingBytes)
    : IInboundPacket<SetGameTypeModRequest>
{
    public static SetGameTypeModRequest Parse(ref PacketReader reader)
    {
        var x = reader.Remaining >= 2 ? reader.ReadUInt16() : -1;
        var y = reader.Remaining >= 4 ? reader.ReadInt32() : -1;
        var index = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        return new SetGameTypeModRequest(x, y, index, reader.Remaining);
    }
}

public sealed class SetGameTypeModHandler(GameContext game, ILogger<SetGameTypeModHandler>? logger = null)
    : IPacketHandler<SetGameTypeModRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<SetGameTypeModHandler>.Instance;

    public void Handle(ClientSession session, SetGameTypeModRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[op103] 审计 x={X} y={Y} idx={Index} stage={Stage} 剩余={Remaining}B from={Remote} playerId={PlayerId}" +
            "（语义未钉死，未改房间状态）",
            request.X, request.Y, request.Index, session.Stage, request.RemainingBytes,
            session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record RespondToBanPlayerRequest(int PayloadLength)
    : IInboundPacket<RespondToBanPlayerRequest>
{
    public static RespondToBanPlayerRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class RespondToBanPlayerHandler(GameContext game, ILogger<RespondToBanPlayerHandler>? logger = null)
    : IPacketHandler<RespondToBanPlayerRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<RespondToBanPlayerHandler>.Instance;

    public void Handle(ClientSession session, RespondToBanPlayerRequest request)
    {
        _ = game;
        _logger.LogWarning(
            "[op105] 收到空体包 payload={PayloadLength}B stage={Stage} from={Remote} playerId={PlayerId}" +
            "（EN v18 静态分析为死代码，此日志即新证据）",
            request.PayloadLength, session.Stage, session.RemoteEndPoint, session.PlayerId);
    }
}
