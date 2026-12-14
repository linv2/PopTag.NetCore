using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Lobby;

// C→S op 75：创建房间。payload = CipherStr(roomName) + CipherStr(password) + E1(mode)
// + E1(playerCount，clamp 0..8) + playerCount×E1(bomber) + E1(sessionType) + E4(ruleId)。
// mode 0 = 练习/AI 房、1 = 普通房；sessionType 15 练习、0 普通、14 怪物、16 激战。
// 建房后按模式布置槽位，下发进房链，并把新房广播给仍在大厅的其他玩家（op 86 add）。
public sealed record CreateSessionRequest(
    string RoomName,
    string Password,
    int Mode,
    IReadOnlyList<int> Bombers,
    int SessionType,
    int RuleId) : IInboundPacket<CreateSessionRequest>
{
    public static CreateSessionRequest Parse(ref PacketReader reader)
    {
        var roomName = reader.ReadCipherString();
        var password = reader.ReadCipherString();
        var mode = reader.ReadByte();
        var playerCount = Math.Clamp(reader.ReadByte(), 0, 8);
        var bombers = new int[playerCount];
        for (var i = 0; i < playerCount; i++)
        {
            bombers[i] = reader.ReadByte();
        }

        var sessionType = reader.ReadByte();
        var ruleId = reader.ReadInt32();
        return new CreateSessionRequest(roomName, password, mode, bombers, sessionType, ruleId);
    }

    // 房间密码脱敏。
    public override string ToString() =>
        $"CreateSessionRequest {{ RoomName = {RoomName}, Password = <{Password.Length}字>, Mode = {Mode}, " +
        $"Bombers = [{string.Join(", ", Bombers)}], SessionType = {SessionType}, RuleId = {RuleId} }}";
}

public sealed class CreateSessionHandler(GameContext game, ILogger<CreateSessionHandler>? logger = null)
    : IPacketHandler<CreateSessionRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<CreateSessionHandler>.Instance;

    public void Handle(ClientSession session, CreateSessionRequest request)
    {
        var ownerUserId = HandlerSupport.Player(game, session)?.UserId ?? 0;
        var room = new Game.Room(game)
        {
            // 必须先分配 sessionId 再注册，否则房间索引键与 room.SessionId 不一致。
            SessionId = game.LobbyRooms.AllocateSessionId(),
            OwnerUserId = ownerUserId,
            SessionMode = request.Mode,
            SessionType = request.SessionType,
            RuleId = request.RuleId,
            Name = request.RoomName,
            Password = request.Password,
            LocalBombers = request.Bombers,
            // 默认图用 Room 的图名派生值（Patrit14），不再写死 mapId。
        };
        Game.Room.Enter(game, room, session);

        _logger.LogInformation(
            "[CreateSession] mode={Mode} ({RoomMode}) type={SessionType} rule={RuleId} name='{RoomName}' " +
            "pw={HasPassword} players={PlayerCount} bombers={Bombers}",
            request.Mode, room.Mode, request.SessionType, request.RuleId, request.RoomName,
            request.Password.Length > 0, request.Bombers.Count, request.Bombers);

        var player = HandlerSupport.Player(game, session);
        if (room.Mode == RoomMode.Monster && Game.Room.DefaultMonsterMap() is { } defaultMap)
        {
            room.MapId = defaultMap.MapId;
            room.ActiveMapId = defaultMap.MapId;
            room.ThemeId = defaultMap.ThemeId;
        }

        if (player is not null)
        {
            room.InitializeLayout(player, session, request.Bombers);
        }

        RoomEntryChain.SendRoomEntryChain(session, room);
        session.Stage = HandlerSupport.RoomStage;
        // 建房者已经切入房间舞台；把新房广播给仍在大厅的其他玩家（op 86 add）。
        game.LobbyRooms.Publish(room, room.ToRoomEntry(ownerUserId), creator: session);
    }
}
