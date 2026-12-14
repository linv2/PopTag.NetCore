using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 65 / 68 / 70。名字是 opcode_recv.yaml 旧表沿袭，与 EN v18 实际语义不符，
// 保留名字只为避免与上游表分叉；真实语义：
// - op 65（旧名 MyInfoReq）：MyPage 提交修改个人资料，payload
//   E1 Str Str E1 Str E1 Str Str E1（字段含生日/情侣宣言/名字/签名一类，映射未钉死）。
//   发完本地关窗，无等待锁、不期待回应；审计消费只记 E1 值与串长，不把字符串写进档案。
// - op 68（旧名 UserInfoDetailReq）：按名字查用户位置/状态，payload CipherStr(targetName)。
//   回应 S→C op 74 必须回应——不回则客户端等待标志永不清，之后每次点查只弹 WaitPlease。
// - op 70（旧名 GuildInfoReq）：向对方发起需确认的请求（疑交易邀请），
//   payload E1(type 0/1/2) + CipherStr(targetName)；回应 opcode 号未钉死，审计消费不编造回应。
// 三者均为宽容读取（剩余不足按缺失），尾部字节只记数。
public sealed record MyInfoRequest(
    IReadOnlyList<int> Values,
    IReadOnlyList<int> StringLengths,
    int RemainingBytes) : IInboundPacket<MyInfoRequest>
{
    public static MyInfoRequest Parse(ref PacketReader reader)
    {
        var values = new List<int>();
        var stringLengths = new List<int>();
        // E1 Str Str E1 Str E1 Str Str E1
        if (reader.Remaining >= 1)
        {
            values.Add(reader.ReadByte());
        }

        for (var i = 0; i < 2; i++)
        {
            if (reader.Remaining >= 2)
            {
                stringLengths.Add(reader.ReadCipherString().Length);
            }
        }

        if (reader.Remaining >= 1)
        {
            values.Add(reader.ReadByte());
        }

        if (reader.Remaining >= 2)
        {
            stringLengths.Add(reader.ReadCipherString().Length);
        }

        if (reader.Remaining >= 1)
        {
            values.Add(reader.ReadByte());
        }

        for (var i = 0; i < 2; i++)
        {
            if (reader.Remaining >= 2)
            {
                stringLengths.Add(reader.ReadCipherString().Length);
            }
        }

        if (reader.Remaining >= 1)
        {
            values.Add(reader.ReadByte());
        }

        return new MyInfoRequest(values, stringLengths, reader.Remaining);
    }
}

public sealed class MyInfoHandler(GameContext game, ILogger<MyInfoHandler>? logger = null)
    : IPacketHandler<MyInfoRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<MyInfoHandler>.Instance;

    public void Handle(ClientSession session, MyInfoRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[MyInfo] op65 提交修改个人资料 e1={Values} 串长={StringLengths} 剩余={Remaining}B " +
            "from={Remote} playerId={PlayerId}（审计消费，字段映射未钉死，未落档案）",
            request.Values, request.StringLengths, request.RemainingBytes,
            session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record UserInfoDetailRequest(string TargetName, int RemainingBytes)
    : IInboundPacket<UserInfoDetailRequest>
{
    public static UserInfoDetailRequest Parse(ref PacketReader reader)
    {
        var targetName = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        return new UserInfoDetailRequest(targetName, reader.Remaining);
    }
}

public sealed class UserInfoDetailHandler(GameContext game, ILogger<UserInfoDetailHandler>? logger = null)
    : IPacketHandler<UserInfoDetailRequest>
{
    // 频道名固定取第一个频道（原 EN_CHANNELS.first().name）。
    private const string FirstChannelName = "PopTag-Forever";

    private readonly ILogger _logger = logger ?? NullLogger<UserInfoDetailHandler>.Instance;

    public void Handle(ClientSession session, UserInfoDetailRequest request)
    {
        var profile = string.IsNullOrWhiteSpace(request.TargetName)
            ? null
            : game.Players.FindByCharName(request.TargetName);
        if (profile is null)
        {
            _logger.LogDebug(
                "[UserLocation] op68 查无此人 name='{TargetName}' by playerId={PlayerId}",
                request.TargetName, session.PlayerId);
            session.Send(new UserLocationResultPacket(Found: false));
            return;
        }

        var targetSession = game.ConnectedClients()
            .FirstOrDefault(c => c.PlayerId == profile.UserId);
        var room = targetSession is null ? null : HandlerSupport.RoomOf(targetSession);
        _logger.LogDebug(
            "[UserLocation] op68 name='{CharName}' online={Online} room={RoomId} by playerId={PlayerId}",
            profile.CharName, targetSession is not null, room?.SessionId, session.PlayerId);
        session.Send(new UserLocationResultPacket(
            Found: true,
            Name: profile.CharName,
            PresenceState: targetSession is not null
                ? UserInfoSender.PresenceInChannel
                : UserInfoSender.PresenceNotLoggedIn,
            UserId: profile.UserId,
            ChannelName: FirstChannelName,
            RoomIndex: room?.SessionId ?? UserInfoSender.PresenceNoRoom,
            RoomName: room?.Name ?? ""));
    }
}

public sealed record GuildInfoRequest(int Type, string TargetName, int RemainingBytes)
    : IInboundPacket<GuildInfoRequest>
{
    public static GuildInfoRequest Parse(ref PacketReader reader)
    {
        var type = reader.Remaining >= 1 ? reader.ReadByte() : -1;
        var targetName = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        return new GuildInfoRequest(type, targetName, reader.Remaining);
    }
}

public sealed class GuildInfoHandler(GameContext game, ILogger<GuildInfoHandler>? logger = null)
    : IPacketHandler<GuildInfoRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<GuildInfoHandler>.Instance;

    public void Handle(ClientSession session, GuildInfoRequest request)
    {
        _ = game;
        _logger.LogInformation(
            "[AskExchange] op70 向对方发起请求 type={Type} target='{TargetName}' 剩余={Remaining}B " +
            "from={Remote} playerId={PlayerId}（审计消费，回应 op 号未钉死，未转发）",
            request.Type, request.TargetName, request.RemainingBytes,
            session.RemoteEndPoint, session.PlayerId);
    }
}
