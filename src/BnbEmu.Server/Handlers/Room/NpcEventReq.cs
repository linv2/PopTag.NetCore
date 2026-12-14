using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 156：激战模式 NPC 对话/策略事件上报，固定 6B = E2(slot) + E2(event) + E2(parameter)。
// 目标槽位为激战模式活跃 NPC（4..7）时广播 S→C op 270 NpcEvent；非预期载荷长度跳过消费。
public sealed record NpcEventRequest(
    bool IsValidLength,
    int PayloadLength,
    int SlotIdx,
    int Event,
    int Parameter) : IInboundPacket<NpcEventRequest>
{
    public const int ExpectedPayloadLength = 6;

    public static NpcEventRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != ExpectedPayloadLength)
        {
            return new NpcEventRequest(false, reader.Remaining, 0, 0, 0);
        }

        var slotIdx = reader.ReadUInt16();
        var evt = reader.ReadUInt16();
        var parameter = reader.ReadUInt16();
        return new NpcEventRequest(true, ExpectedPayloadLength, slotIdx, evt, parameter);
    }
}

public sealed class NpcEventHandler(GameContext game, ILogger<NpcEventHandler>? logger = null)
    : IPacketHandler<NpcEventRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<NpcEventHandler>.Instance;

    public void Handle(ClientSession session, NpcEventRequest request)
    {
        _ = game;
        if (!request.IsValidLength)
        {
            _logger.LogWarning("[NpcEventReq] 非预期载荷长度={PayloadLength}B, 跳过消费", request.PayloadLength);
            return;
        }

        var room = HandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        if (!room.IsAiBattle)
        {
            _logger.LogInformation(
                "[NpcEventReq] 非激战模式忽略 slot={SlotIdx} event={Event} param={Parameter}",
                request.SlotIdx, request.Event, request.Parameter);
            return;
        }

        var slot = room.Slots.ElementAtOrDefault(request.SlotIdx);
        if (request.SlotIdx is < 4 or > 7 || slot?.ClientAiOccupant is null)
        {
            _logger.LogWarning(
                "[NpcEventReq] 非活跃 AI 槽位 slot={SlotIdx} event={Event} param={Parameter}",
                request.SlotIdx, request.Event, request.Parameter);
            return;
        }

        HandlerSupport.BroadcastOrSend(
            room, session,
            new NpcEventPacket(Slot: request.SlotIdx, Event: request.Event, Parameter: request.Parameter));
    }
}
