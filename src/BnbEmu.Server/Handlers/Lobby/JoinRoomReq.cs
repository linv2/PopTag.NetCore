using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Lobby;

// C→S op 76：加入已有房间（大厅房间列表双击某一间房）。
// payload = E2(roomId) + E4(handle，与 op 87/86 条目的 handle 同源) + CipherStr(password)
// + E1(localPlayerCount，clamp 0..8) + N×E1(bomber)。
// 成功时走与 op 75 建房相同的进房链（selfSlots 指向新入座槽位），房内其他玩家收增量同步；
// 失败时回 S→C op 83 EnterSessionResult 错误码（1 密码错误 / 2 不可加入）。
public sealed record JoinRoomRequest(
    int RoomId,
    int Handle,
    string Password,
    IReadOnlyList<int> Bombers) : IInboundPacket<JoinRoomRequest>
{
    public static JoinRoomRequest Parse(ref PacketReader reader)
    {
        var roomId = reader.ReadUInt16();
        var handle = reader.ReadInt32();
        var password = reader.ReadCipherString();
        var playerCount = Math.Clamp(reader.ReadByte(), 0, DomainConstants.MaxSessionSlots);
        var bombers = new int[playerCount];
        for (var i = 0; i < playerCount; i++)
        {
            bombers[i] = reader.ReadByte();
        }

        return new JoinRoomRequest(roomId, handle, password, bombers);
    }

    // 房间密码脱敏。
    public override string ToString() =>
        $"JoinRoomRequest {{ RoomId = {RoomId}, Handle = {Handle}, Password = <{Password.Length}字>, " +
        $"Bombers = [{string.Join(", ", Bombers)}] }}";
}

public sealed class JoinRoomHandler(GameContext game, ILogger<JoinRoomHandler>? logger = null)
    : IPacketHandler<JoinRoomRequest>
{

    private readonly ILogger _logger = logger ?? NullLogger<JoinRoomHandler>.Instance;

    public void Handle(ClientSession session, JoinRoomRequest request)
    {
        var targetRoom = game.RoomById(request.RoomId);

        void Reject(int result, string reason)
        {
            _logger.LogInformation(
                "[JoinRoomReq] 拒绝加入 room={RoomId} handle={Handle}: {Reason}",
                request.RoomId, request.Handle, reason);
            session.Send(new EnterSessionResultPacket(
                SessionId: request.RoomId,
                SessionType: targetRoom?.SessionType ?? SessionKind.Practice,
                Result: result));
        }

        if (targetRoom is null)
        {
            Reject(SessionEnterResult.CantJoin, "房间不存在");
            return;
        }

        if (targetRoom.SessionId != request.RoomId)
        {
            Reject(SessionEnterResult.CantJoin, $"房号不匹配 (当前 {targetRoom.SessionId})");
            return;
        }

        var roomHandle = targetRoom.OwnerUserId != 0
            ? targetRoom.OwnerUserId
            : targetRoom.Slots.ElementAtOrDefault(targetRoom.ChiefSlotIndex())?.HumanUserId ?? 0;
        if (request.Handle != 0 && roomHandle != 0 && request.Handle != roomHandle)
        {
            Reject(SessionEnterResult.CantJoin, $"handle 不匹配 (当前 {roomHandle})");
            return;
        }

        if (targetRoom.Password.Length > 0 && targetRoom.Password != request.Password)
        {
            Reject(SessionEnterResult.WrongPassword, "密码错误");
            return;
        }

        if (request.Bombers.Count <= 0)
        {
            Reject(SessionEnterResult.CantJoin, "本地玩家数非法");
            return;
        }

        var player = HandlerSupport.Player(game, session) ?? game.Players.ActiveProfile;
        targetRoom.Post(() =>
        {
            if (!ReferenceEquals(game.RoomById(targetRoom.SessionId), targetRoom))
            {
                Reject(SessionEnterResult.CantJoin, "房间已解散");
                return;
            }

            var entryResult = new EnterSessionResultPacket(
                SessionId: targetRoom.SessionId,
                SessionType: targetRoom.SessionType);
            var joinedSlots = RoomJoin.JoinRoomAndSendEntryChain(
                session, targetRoom, player, request.Bombers.Count, request.Bombers, entryResult);
            if (joinedSlots is null)
            {
                Reject(SessionEnterResult.CantJoin, "房间已开局或没有可入座的空槽");
                return;
            }

            _logger.LogInformation(
                "[JoinRoomReq] room={RoomId} {CharName} ({UserId}) 加入 -> slots={Slots} bombers={Bombers}",
                request.RoomId, player.CharName, player.UserId, joinedSlots,
                joinedSlots.Select(i => targetRoom.Slots[i].Bomber));
        });
    }
}
