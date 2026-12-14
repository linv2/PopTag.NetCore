using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
// Handlers.Room 命名空间与 Game.Room 类型同名，显式别名消歧。
using GameRoom = BnbEmu.Server.Game.Room;

namespace BnbEmu.Server.Handlers.Battle;

// 激战 handler 共用解析：会话 → 房间 → 对局（对照原 ClientSocket.room / Room.battle）。
// 原版 c.room 按槽位绑定遍历房间定位；.NET 版 GameContext.RoomOf 先看会话上维护的
// Room 引用、回落遍历房间成员，语义等价。无房间/无对局时各 handler 静默消费（原版 ?. 链）。
internal static class BattleHandlerSupport
{
    public static GameRoom? RoomOf(ClientSession session) =>
        session.Game.RoomOf(session) as GameRoom;

    public static BattleSession? BattleOf(ClientSession session) =>
        RoomOf(session)?.Battle;

    // 会话在本房的真人槽位下标（原 room.slots.indexOfFirst { it.humanClient === c }），不在房返回 -1。
    public static int SlotIndexOf(GameRoom room, ClientSession session)
    {
        for (var i = 0; i < room.Slots.Length; i++)
        {
            if (ReferenceEquals(room.Slots[i].HumanClient, session))
            {
                return i;
            }
        }

        return -1;
    }

    // 是否地图脚本控制权持有者：槽位 state 带房主位（FLAG_CHIEF，与地图脚本控制权同一位）。
    public static bool IsChief(GameRoom room, int slotIndex) =>
        slotIndex >= 0 && (room.Slots[slotIndex].State & Packets.Room.SlotFlag.Chief) != 0;
}
