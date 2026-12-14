using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Lobby;

// C→S op 82（旧名 AJoinSessionReq）：实为创建广场（Square）会话请求。
// payload = CipherStr(roomName) + CipherStr(password) [+ E1(flag) + E1(type)]，广场建房对话框确认时发。
// 本模拟器无广场会话系统：审计记录后回失败码 3（CantCreateRoom），清客户端等待锁、
// 弹「无法创建房间」，不硬回成功进不存在的进场链。密码只记长度、不落日志。
// 全部字段宽容读取（剩余不足按空/-1），与原 handler 一致。
public sealed record AJoinSessionRequest(
    string RoomName,
    int PasswordLength,
    int Flag,
    int Type,
    int RemainingBytes) : IInboundPacket<AJoinSessionRequest>
{
    public static AJoinSessionRequest Parse(ref PacketReader reader)
    {
        var roomName = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var passwordLength = reader.Remaining >= 2 ? reader.ReadCipherString().Length : -1;
        var flag = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        var type = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        return new AJoinSessionRequest(roomName, passwordLength, flag, type, reader.Remaining);
    }
}

public sealed class AJoinSessionHandler(GameContext game, ILogger<AJoinSessionHandler>? logger = null)
    : IPacketHandler<AJoinSessionRequest>
{
    // S→C op 82 结果码 3 = CantCreateRoom。
    private const int ResultCantCreateRoom = 3;

    private readonly ILogger _logger = logger ?? NullLogger<AJoinSessionHandler>.Instance;

    public void Handle(ClientSession session, AJoinSessionRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[Square] op82 创建广场会话 roomName='{RoomName}' 密码长={PasswordLength} flag={Flag} type={Type} " +
            "剩余={Remaining}B from={Remote} playerId={PlayerId}（广场未实现，回 CantCreateRoom）",
            request.RoomName, request.PasswordLength, request.Flag, request.Type,
            request.RemainingBytes, session.RemoteEndPoint, session.PlayerId);
        session.Send(new AutoJoinSessionResultPacket(Result: ResultCantCreateRoom));
    }
}
