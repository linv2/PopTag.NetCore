using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 90：房主在房间内直接点击踢人。包体 5B = E4(targetUserId) + E1(bySuperChief)。
// 回应广播 S→C op 101 RemovePlayer(slotId, userId, banned)，由 Room.RemoveServerBot 内部下发；
// 非房主请求忽略，对局中不处理。
public sealed record RemovePlayerRequest(int TargetUserId, int BySuperChief)
    : IInboundPacket<RemovePlayerRequest>
{
    public static RemovePlayerRequest Parse(ref PacketReader reader)
    {
        var targetUserId = reader.ReadInt32();
        var bySuperChief = reader.ReadByte();
        return new RemovePlayerRequest(targetUserId, bySuperChief);
    }
}

public sealed class RemovePlayerHandler(GameContext game, ILogger<RemovePlayerHandler>? logger = null)
    : IPacketHandler<RemovePlayerRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<RemovePlayerHandler>.Instance;

    public void Handle(ClientSession session, RemovePlayerRequest request)
    {
        _ = game;
        var room = HandlerSupport.RoomOf(session);
        if (room is null || room.Battle is not null)
        {
            return;
        }

        var chiefSlot = room.Slots.ElementAtOrDefault(room.ChiefSlotIndex());
        if (chiefSlot?.HumanClient is not null && !ReferenceEquals(chiefSlot.HumanClient, session))
        {
            _logger.LogWarning(
                "[HostAskBanPlayer] 非房主请求踢人 targetUserId={TargetUserId}，已忽略", request.TargetUserId);
            return;
        }

        var targetSlotIdx = -1;
        for (var i = 0; i < room.Slots.Length; i++)
        {
            if (room.Slots[i].BotOccupant?.Profile.UserId == request.TargetUserId)
            {
                targetSlotIdx = i;
                break;
            }
        }

        if (targetSlotIdx < 0)
        {
            _logger.LogDebug(
                "[HostAskBanPlayer] 未找到对应 Bot 槽位 targetUserId={TargetUserId} bySuperChief={BySuperChief}",
                request.TargetUserId, request.BySuperChief);
            return;
        }

        room.RemoveServerBot(targetSlotIdx, banned: request.BySuperChief != 0, broadcast: true);
    }
}
