using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Lobby;

// C→S op 67：房间/会话详情请求（大厅房间列表里点某一间房看详情）。
// payload = E2(sessionId) + E4(serial)；回应 S→C op 85 RoomDetailInfo（8 槽名单），
// 请求带来的房号/序号只用于校验与记录，op 85 的 body 不含这两个字段。
public sealed record RoomDetailInfoRequest(int SessionId, int Serial) : IInboundPacket<RoomDetailInfoRequest>
{
    public static RoomDetailInfoRequest Parse(ref PacketReader reader)
    {
        var sessionId = reader.ReadUInt16();
        var serial = reader.ReadInt32();
        return new RoomDetailInfoRequest(sessionId, serial);
    }
}

public sealed class RoomDetailInfoHandler(GameContext game, ILogger<RoomDetailInfoHandler>? logger = null)
    : IPacketHandler<RoomDetailInfoRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<RoomDetailInfoHandler>.Instance;

    public void Handle(ClientSession session, RoomDetailInfoRequest request)
    {
        var self = HandlerSupport.Player(game, session);
        var selfName = self?.CharName is { Length: > 0 } name
            ? name
            : game.Players.ActiveProfile.CharName;

        // 房内名单只列真人，AI/空槽发空让客户端留白（真端也只放真人）。
        var room = HandlerSupport.RoomOf(session);
        var slots = room is not null
            ? room.Slots.Select(slot =>
            {
                var player = HandlerSupport.ProtocolProfile(game, slot);
                if (player is null)
                {
                    return null;
                }

                return new RoomDetailSlot(
                    Name: ReferenceEquals(slot.HumanClient, session) && selfName.Length > 0
                        ? selfName
                        : player.CharName,
                    Level: player.Level,
                    PlayState: 0,
                    Chief: (slot.State & SlotFlag.Chief) != 0 ? 1 : 0);
            }).ToList()
            : Enumerable.Repeat<RoomDetailSlot?>(null, DomainConstants.MaxSessionSlots).ToList();

        // 玩家还在大厅、尚未建房时名单全空：至少要有房主，否则详情对话框 8 个槽全白。
        if (slots.All(s => s is null) && self is not null)
        {
            slots[0] = new RoomDetailSlot(
                Name: selfName.Length > 0 ? selfName : self.CharName,
                Level: self.Level,
                Chief: 1);
        }

        var desc = slots
            .Select((s, i) => s is null ? null : $"{i}:{s.Name} Lv{s.Level}{(s.Chief == 1 ? "(房主)" : "")}")
            .OfType<string>();
        _logger.LogInformation(
            "[RoomDetailInfoReq] 房号={SessionId} 序号={Serial} 名单={Slots}",
            request.SessionId, request.Serial, desc);

        session.Send(new RoomDetailInfoPacket(Slots: slots));
    }
}
