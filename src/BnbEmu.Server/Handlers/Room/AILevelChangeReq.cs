using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 88：设置电脑敌人等级/角色，载荷 4B = E1(chiefSlot) + E1(slotIdx) + E1(charId) + E1(aiLevel)。
// charId 是槽位控件的 AI 角色/头像 id（13=随机）或 NPC 选择器选中值（20..23），不是等级；
// aiLevel 是难度档绝对值 0..4（客户端点 +/- 后夹到 0..4 发出）。
// 服务端必须回 S→C op 103 PracticeSetSlotAI 才能清客户端等待锁，其第 3 字段被限定为槽位号（≤7）。
// 激战模式（槽 4..7）可同时设置电脑角色类型，并先广播 op 105 SlotBomber。
public sealed record AILevelChangeRequest(
    int ChiefSlot,
    int SlotIdx,
    int CharId,
    int AiLevel) : IInboundPacket<AILevelChangeRequest>
{
    public static AILevelChangeRequest Parse(ref PacketReader reader)
    {
        var chiefSlot = reader.ReadByte();
        var slotIdx = reader.ReadByte();
        var charId = reader.ReadByte();
        var aiLevel = reader.ReadByte();
        return new AILevelChangeRequest(chiefSlot, slotIdx, charId, aiLevel);
    }
}

public sealed class AILevelChangeHandler(GameContext game, ILogger<AILevelChangeHandler>? logger = null)
    : IPacketHandler<AILevelChangeRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<AILevelChangeHandler>.Instance;

    public void Handle(ClientSession session, AILevelChangeRequest request)
    {
        _ = game;
        var level = Math.Clamp(request.AiLevel, 0, 4);
        var room = HandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        var slot = room.Slots.ElementAtOrDefault(request.SlotIdx);
        if (room.IsAiBattle)
        {
            if (request.SlotIdx is < 4 or > 7 || slot is null)
            {
                _logger.LogWarning("[AILevelChangeReq] 激战模式忽略越界/真人槽 slot={SlotIdx}", request.SlotIdx);
                return;
            }

            var refSlot = request.ChiefSlot is >= 0 and <= 3 &&
                          room.Slots[request.ChiefSlot].Occupant is SlotOccupant.Human
                ? request.ChiefSlot
                : room.ChiefSlotIndex();
            slot.AssignClientAi(level);
            if (Game.Room.IsBattleNpcBomber(request.CharId) || request.CharId is >= 0 and <= 15)
            {
                slot.Bomber = request.CharId;
            }

            var effectiveBomber = slot.Bomber;
            _logger.LogInformation(
                "激战模式设置AI槽位{SlotIdx} 角色={Bomber} 难度={Level} refSlot={RefSlot}",
                request.SlotIdx, effectiveBomber, level, refSlot);
            HandlerSupport.BroadcastOrSend(
                room, session,
                new SlotBomberPacket(Slot: request.SlotIdx, Bomber: effectiveBomber),
                new PracticeSetSlotAiPacket(
                    Slot: request.SlotIdx, IsAi: true, RefSlot: refSlot, AiLevel: level));
            return;
        }

        slot?.AssignClientAi(level);
        _logger.LogInformation("设置AI槽位{SlotIdx}等级到{Level}", request.SlotIdx, level);
        HandlerSupport.BroadcastOrSend(
            room, session,
            new PracticeSetSlotAiPacket(
                Slot: request.SlotIdx, IsAi: true, RefSlot: request.SlotIdx, AiLevel: level));
    }
}
