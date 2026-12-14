using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 7：进频道新连线的首包（server = CConnectPool::OnConnEstablished）。
// EN 36B：E1(userCount 1..2) + 每人 [令牌串(角色名) + E4(userId) + E4(保留)] +
// 8B 校验码（原文）+ E1(flag0) + E1(flag1) + E4(频道 hash)×2 + E1(尾部标志)。
// 尾部字段全部宽容读取（剩余不足按 0），与原 handler 一致。
// 回应批次（enter-channel.pcap 线序）：[48 PermissionInfo 空体, 13 ChannelsState,
// 14 ChannelsGameState, 97 ChangeStage(大厅), 122 金币同步, 87 RoomList, 423 WelcomeNotice]；
// 之后客户端跟发 297/302/310/64/293/78 批次，整套回应由 StageInitReq(op 78) 触发。
public sealed record OnConnEstablishedUser(string Name, int UserId, int Reserved);

public sealed record OnConnEstablishedRequest(
    int UserCount,
    IReadOnlyList<OnConnEstablishedUser> Users,
    int AuthChecksumHigh,
    int AuthChecksumLow,
    int Flag0,
    int Flag1,
    int ChannelHash1,
    int ChannelHash2,
    int TailFlag) : IInboundPacket<OnConnEstablishedRequest>
{
    public static OnConnEstablishedRequest Parse(ref PacketReader reader)
    {
        var userCount = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var users = new List<OnConnEstablishedUser>();
        if (userCount is >= 1 and <= 2)
        {
            for (var i = 0; i < userCount; i++)
            {
                var name = reader.ReadTokenString();
                var userId = reader.ReadInt32();
                var reserved = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
                users.Add(new OnConnEstablishedUser(name, userId, reserved));
            }
        }

        // 8B 校验码为原文（无混淆），按两个大端 u32 读。
        var authHigh = reader.Remaining >= 4 ? ReadRawInt32(ref reader) : 0;
        var authLow = reader.Remaining >= 4 ? ReadRawInt32(ref reader) : 0;
        var flag0 = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var flag1 = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        var hash1 = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
        var hash2 = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
        var tail = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        return new OnConnEstablishedRequest(
            userCount, users, authHigh, authLow, flag0, flag1, hash1, hash2, tail);
    }

    private static int ReadRawInt32(ref PacketReader reader)
    {
        var bytes = reader.ReadRawBytes(4);
        return (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
    }
}

public sealed class OnConnEstablishedHandler(GameContext game, ILogger<OnConnEstablishedHandler>? logger = null)
    : IPacketHandler<OnConnEstablishedRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<OnConnEstablishedHandler>.Instance;

    public void Handle(ClientSession session, OnConnEstablishedRequest request)
    {
        if (request.UserCount is < 1 or > 2)
        {
            return;
        }

        var boundUsers = new List<string>();
        for (var i = 0; i < request.Users.Count; i++)
        {
            var user = request.Users[i];
            // 读取/创建唯一玩家档案并绑定连线会话引用。
            var profile = game.Players.BindConnection(user.UserId, user.Name);
            if (i == 0 || session.PlayerId is null)
            {
                session.PlayerId = profile.UserId;
            }

            boundUsers.Add($"{profile.UserId}:{profile.CharName}");
        }

        if (game.Config.DebugMode)
        {
            _logger.LogInformation(
                "[OnConnEstablished] userCount={UserCount}, users={Users}, auth=(0x{AuthHigh:X}, 0x{AuthLow:X}), " +
                "flags=({Flag0}, {Flag1}), channelHash=(0x{Hash1:X}, 0x{Hash2:X}), tail={Tail}",
                request.UserCount, boundUsers, request.AuthChecksumHigh, request.AuthChecksumLow,
                request.Flag0, request.Flag1, request.ChannelHash1, request.ChannelHash2, request.TailFlag);
        }

        session.Send(
            new PermissionInfoPacket(),
            ChannelsStatePacket.FromDomain(game.Config),
            new ChannelsGameStatePacket(),
            new ChangeStagePacket(),
            new UserDynamicInfoValuePacket(Key: 0, Value: game.Players.LucciOf(session)),
            game.LobbyRooms.RoomList(),
            new WelcomeNoticePacket());
        // ChangeStage 默认把客户端切进大厅（stage 11）；记录为「进商城前的来源舞台」基准。
        session.Stage = HandlerSupport.LobbyStage;
    }
}
