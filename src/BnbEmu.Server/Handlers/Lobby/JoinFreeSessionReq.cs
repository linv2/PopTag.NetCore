using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Lobby;

// C→S op 77：快速加入空闲房间（大厅「快速加入 / 自动配对」按钮）。
// payload = E1(localPlayerCount，clamp 0..8) + N×E1(bomber) + E2(filter1) + E2(filter2)。
// 大厅有空闲房间则加入它（回 S→C op 84 成功包后走与 op 75/76 相同的进房链）；
// 没有房间则回结果码 2（CantFindEmptyRoom），服务端不自动建房。
// 进行中（Battle != null）的房间不参加匹配；候选按房号排序保证选择确定，逐个尝试。
public sealed record JoinFreeSessionRequest(
    IReadOnlyList<int> Bombers,
    int Filter1,
    int Filter2) : IInboundPacket<JoinFreeSessionRequest>
{
    public static JoinFreeSessionRequest Parse(ref PacketReader reader)
    {
        var playerCount = Math.Clamp(reader.ReadByte(), 0, DomainConstants.MaxSessionSlots);
        var bombers = new int[playerCount];
        for (var i = 0; i < playerCount; i++)
        {
            bombers[i] = reader.ReadByte();
        }

        var filter1 = reader.ReadUInt16();
        var filter2 = reader.ReadUInt16();
        return new JoinFreeSessionRequest(bombers, filter1, filter2);
    }
}

public sealed class JoinFreeSessionHandler(GameContext game, ILogger<JoinFreeSessionHandler>? logger = null)
    : IPacketHandler<JoinFreeSessionRequest>
{

    private readonly ILogger _logger = logger ?? NullLogger<JoinFreeSessionHandler>.Instance;

    public void Handle(ClientSession session, JoinFreeSessionRequest request)
    {
        void Reject(string reason)
        {
            _logger.LogInformation(
                "[JoinFreeSessionReq] players={PlayerCount} bombers={Bombers} filter=({Filter1},{Filter2}) " +
                "-> CantFindEmptyRoom ({Reason})",
                request.Bombers.Count, request.Bombers, request.Filter1, request.Filter2, reason);
            session.Send(new JoinFreeSessionResultPacket(Result: JoinFreeSessionResultPacket.NoRoom));
        }

        if (request.Bombers.Count <= 0)
        {
            Reject("本地玩家数为 0");
            return;
        }

        var candidates = game.AllRooms()
            .OrderBy(r => r.SessionId)
            .Where(r => r.Password.Length == 0 && r.Battle is null)
            .ToArray();
        if (candidates.Length == 0)
        {
            Reject("当前没有可加入的房间（或都在对局中）");
            return;
        }

        var player = HandlerSupport.Player(game, session) ?? game.Players.ActiveProfile;

        void TryJoin(int index)
        {
            if (index >= candidates.Length)
            {
                Reject("房间已开局或没有空槽");
                return;
            }

            var candidate = candidates[index];
            candidate.Post(() =>
            {
                if (!ReferenceEquals(game.RoomById(candidate.SessionId), candidate))
                {
                    TryJoin(index + 1);
                    return;
                }

                var entryResult = new JoinFreeSessionResultPacket(
                    Result: 0,
                    Session: candidate.SessionId,
                    Seq: candidate.OwnerUserId,
                    SessionType: candidate.SessionType,
                    State: 0);
                var joinedSlots = RoomJoin.JoinRoomAndSendEntryChain(
                    session, candidate, player, request.Bombers.Count, request.Bombers, entryResult);
                if (joinedSlots is null)
                {
                    // 该房间在 post 间隙开局或满员：试下一个候选房间，不直接拒绝。
                    TryJoin(index + 1);
                    return;
                }

                _logger.LogInformation(
                    "[JoinFreeSessionReq] 匹配房间 room={RoomId} {CharName} ({UserId}) -> slots={Slots}",
                    candidate.SessionId, player.CharName, player.UserId, joinedSlots);
            });
        }

        TryJoin(0);
    }
}
