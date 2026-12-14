using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 89：踢出电脑敌人 / 打开关闭槽位，载荷 1B = E1((slotIdx<<4)|(action&0x0F))。
// action&1==1 关闭槽位（回 op 106 state=1 + op 103 isAI=false）；
// action&1==0 开放槽位/自动加入 AI（回 op 106 state=2, 114, 104, 105, 103，与进房槽位设置一致）。
// 真人槽与客户端 AI 槽分流：普通 PvP/怪物全槽真人逻辑，激战 0..3 真人、4..7 客户端 AI，练习全客户端 AI。
public sealed record OpenCloseSlotRequest(int SlotIdx, int Action) : IInboundPacket<OpenCloseSlotRequest>
{
    public bool IsClosing => (Action & 1) != 0;

    public static OpenCloseSlotRequest Parse(ref PacketReader reader)
    {
        var raw = reader.ReadByte();
        return new OpenCloseSlotRequest((raw >> 4) & 0x0F, raw & 0x0F);
    }
}

public sealed class OpenCloseSlotHandler(GameContext game) : IPacketHandler<OpenCloseSlotRequest>
{
    public void Handle(ClientSession session, OpenCloseSlotRequest request)
    {
        _ = game;
        var room = HandlerSupport.RoomOf(session);
        if (room is null || request.SlotIdx < 0 || request.SlotIdx >= room.Slots.Length)
        {
            return;
        }

        switch (room.Mode)
        {
            case RoomMode.NormalPvp:
            case RoomMode.Monster:
                HandleHumanSlotToggle(room, session, request.SlotIdx, request.IsClosing);
                break;
            case RoomMode.AiBattle:
                if (request.SlotIdx <= 3)
                {
                    HandleHumanSlotToggle(room, session, request.SlotIdx, request.IsClosing);
                }
                else
                {
                    HandleClientAiToggle(room, session, request.SlotIdx, request.IsClosing);
                }

                break;
            case RoomMode.Practice:
                HandleClientAiToggle(room, session, request.SlotIdx, request.IsClosing);
                break;
        }

        room.SyncLobby();
    }

    // 真人/普通玩家槽位开关：必须回 op 106 才能清等待锁，否则客户端卡死；
    // 真人已入座保持开放，服务端 Bot 已入座则踢出，空槽按开关切换封闭态且绝不自动填 AI。
    private static void HandleHumanSlotToggle(Game.Room room, ClientSession session, int slotIdx, bool isClosing)
    {
        var slot = room.Slots[slotIdx];
        switch (slot.Occupant)
        {
            case SlotOccupant.Human:
                HandlerSupport.BroadcastOrSend(
                    room, session, new PracticeSlotReadyPacket(Slot: slotIdx, State: 2));
                break;
            case SlotOccupant.ServerBot:
                room.RemoveServerBot(slotIdx, banned: true, broadcast: true);
                HandlerSupport.BroadcastOrSend(
                    room, session, new PracticeSlotReadyPacket(Slot: slotIdx, State: 2));
                break;
            default:
                slot.Clear();
                slot.State = isClosing ? SlotFlag.Closed : 0;
                HandlerSupport.BroadcastOrSend(
                    room, session,
                    new PracticeSlotReadyPacket(Slot: slotIdx, State: isClosing ? 1 : 2));
                break;
        }
    }

    private static void HandleClientAiToggle(Game.Room room, ClientSession session, int slotIdx, bool isClosing)
    {
        var slot = room.Slots[slotIdx];
        if (isClosing)
        {
            slot.Clear();
            slot.State = SlotFlag.Closed;
            HandlerSupport.BroadcastOrSend(
                room, session,
                new PracticeSlotReadyPacket(Slot: slotIdx, State: 1),
                new PracticeSetSlotAiPacket(Slot: slotIdx, IsAi: false, RefSlot: 0, AiLevel: 0));
        }
        else
        {
            var prevLevel = slot.ClientAiOccupant?.Level ?? slot.RememberedAiLevel;
            slot.AssignClientAi(prevLevel);
            var bomberId = room.IsAiBattle
                ? Game.Room.IsBattleNpcBomber(slot.Bomber)
                    ? slot.Bomber
                    : Game.Room.NpcDefaultBomberForSlot(slotIdx)
                : (int)CharacterType.Boz;
            slot.Bomber = bomberId;
            slot.Color = 7;
            slot.State = 0;

            var refSlot = room.IsAiBattle ? room.ChiefSlotIndex() : slotIdx;
            HandlerSupport.BroadcastOrSend(
                room, session,
                new PracticeSlotReadyPacket(Slot: slotIdx, State: 2),
                new SetSlotFanfarePacket(Slot: slotIdx, Bomber: bomberId),
                new SetSlotColorPacket(Slot: slotIdx),
                new PracticeSetPlayerPacket(Slot: slotIdx, Bomber: bomberId),
                new PracticeSetSlotAiPacket(
                    Slot: slotIdx, IsAi: true, RefSlot: refSlot, AiLevel: prevLevel));
        }
    }
}
