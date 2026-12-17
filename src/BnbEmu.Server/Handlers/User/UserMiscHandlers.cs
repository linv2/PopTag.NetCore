using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 65 / 68 / 70。名字是 opcode_recv.yaml 旧表沿袭，与 EN v18 实际语义不符，
// 保留名字只为避免与上游表分叉；真实语义：
// - op 65（旧名 MyInfoReq）：MyPage 提交修改个人资料，payload
//   E1(主人索引) Str(密码) Str(昵称) E1(性别 0男1女) Str(个人介绍)
//   E1(个人信息公开 0私密非0公开) Str(生日) Str(情侣/单身宣言A) E1(修改标志恒1)。
//   字段映射由客户端组包 0x5E2D5B 钉死：首串是改密对话框写入的密码
//   （CUserPasswordDlg，无脏话校验，只记长度不落档案、不打日志内容）；
//   昵称/介绍/生日/宣言分别经 CurseWarningName/Profile/Birthday/CoupleNotice 校验；
//   性别为两单选互斥值，公开开关翻转函数 0x5DD4E8。
//   发完本地关窗，无等待锁、不期待回应；全部资料字段必须落库并在 op73 名片回填，
//   否则重开名片恢复旧值（队长实测公开状态没改：此前只落了介绍）。
// - op 68（旧名 UserInfoDetailReq）：按名字查用户位置/状态，payload CipherStr(targetName)。
//   回应 S→C op 74 必须回应——不回则客户端等待标志永不清，之后每次点查只弹 WaitPlease。
// - op 70（旧名 GuildInfoReq）：向对方发起需确认的请求（疑交易邀请），
//   payload E1(type 0/1/2) + CipherStr(targetName)；回应 opcode 号未钉死，审计消费不编造回应。
// 三者均为宽容读取（剩余不足按缺失），尾部字节只记数。
public sealed record MyInfoRequest(
    int OwnerIndex,
    string Password,
    string Nickname,
    int Gender,
    string Motto,
    int ProfilePublicFlag,
    string Birthday,
    string CoupleNotice,
    int ModifiedFlag,
    int RemainingBytes) : IInboundPacket<MyInfoRequest>
{
    public static MyInfoRequest Parse(ref PacketReader reader)
    {
        // E1(主人索引) Str(密码) Str(昵称) E1(性别) Str(介绍) E1(公开)
        // Str(生日) Str(宣言A) E1(修改标志)，宽容读取：剩余不足按缺失，尾部只记数。
        var ownerIndex = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var password = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var nickname = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var gender = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var motto = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var profilePublicFlag = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var birthday = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var coupleNotice = reader.Remaining >= 2 ? reader.ReadCipherString() : "";
        var modifiedFlag = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        return new MyInfoRequest(
            ownerIndex, password, nickname, gender, motto,
            profilePublicFlag, birthday, coupleNotice, modifiedFlag, reader.Remaining);
    }
}

public sealed class MyInfoHandler(GameContext game, ILogger<MyInfoHandler>? logger = null)
    : IPacketHandler<MyInfoRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<MyInfoHandler>.Instance;

    public void Handle(ClientSession session, MyInfoRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        if (player is null)
        {
            _logger.LogWarning(
                "[MyInfo] op65 提交修改个人资料但连线未绑定玩家 playerId={PlayerId}，忽略",
                session.PlayerId);
            return;
        }

        // 全部资料字段落库（SQLite 即时落盘）；校验失败整单拒绝，旧值保留。
        // 首串为密码，只记长度，绝不落档案/打日志内容。
        var oldName = player.CharName;
        var saved = game.Players.UpdateProfileInfo(
            player.UserId,
            request.Nickname,
            request.Gender,
            request.Motto,
            request.ProfilePublicFlag != 0,
            request.Birthday,
            request.CoupleNotice);
        _logger.LogInformation(
            "[MyInfo] op65 修改资料 playerId={PlayerId} 昵称='{OldName}'→'{NewName}' " +
            "性别={Gender} 公开={ProfilePublic} 介绍长={MottoLength} 生日长={BirthdayLength} " +
            "宣言A长={CoupleLength} 密码长={PasswordLength} 剩余={Remaining}B 保存={Saved}",
            player.UserId, oldName,
            request.Nickname, request.Gender, request.ProfilePublicFlag != 0,
            request.Motto.Length, request.Birthday.Length,
            request.CoupleNotice.Length, request.Password.Length,
            request.RemainingBytes, saved);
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
        // 与名片共用同一套在线状态解析：离线频道名为空，商城走 11，
        // 在房间带真实房号/房名，大厅为等待室哨兵。
        var presence = UserInfoSender.ResolvePresence(game, targetSession);
        _logger.LogDebug(
            "[UserLocation] op68 name='{CharName}' online={Online} room={RoomId} by playerId={PlayerId}",
            profile.CharName, targetSession is not null,
            presence.RoomIndex == UserInfoSender.PresenceNoRoom ? null : presence.RoomIndex,
            session.PlayerId);
        session.Send(new UserLocationResultPacket(
            Found: true,
            Name: profile.CharName,
            PresenceState: presence.State,
            UserId: profile.UserId,
            ChannelName: presence.ChannelName,
            RoomIndex: presence.RoomIndex,
            RoomName: presence.RoomName));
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
