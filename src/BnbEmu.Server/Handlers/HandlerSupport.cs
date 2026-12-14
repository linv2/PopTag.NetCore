using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// handler 共用小工具：舞台 id、会话→档案/房间解析、房间广播回落。
// 业务状态一律经 GameContext 注入访问，不再用原版 object 全局状态。
internal static class HandlerSupport
{
    // 舞台 id（CMainSystem::SetStage 参数，原 packet/ChangeStage.kt 的 ClientStage）。
    public const int LobbyStage = 11;
    public const int RoomStage = 12;
    public const int ShopStage = 14;

    // 客户端 sub_4F748F 判定为「会话/房间舞台」的 id 集合（原 isRoomStage）。
    public static bool IsRoomStage(int stageId) => stageId is 12 or 16 or 17 or 18;

    // 当前连线绑定的玩家档案（原 ClientSocket.player 扩展）。
    public static PlayerProfile? Player(GameContext game, ClientSession session) =>
        game.Players.CurrentPlayer(session);

    // 当前连线所在房间（Game.Room 实现 IRoom，session.Room 由 Game 模块维护）。
    public static Game.Room? RoomOf(ClientSession session) => session.Room as Game.Room;

    // 槽位在协议上呈现的档案：真人查档案仓储，服务端 Bot 用其自带档案（原 protocolProfile 扩展）。
    public static PlayerProfile? ProtocolProfile(GameContext game, Slot slot)
    {
        if (slot.BotOccupant is { } bot)
        {
            return bot.Profile;
        }

        return slot.HumanUserId is { } userId ? game.Players.FindByUserId(userId) : null;
    }

    // 槽位元数据快照（Packets 层 SlotMeta 与 Game.Slot 解耦）。
    public static SlotMeta Meta(Slot slot) => new(State: slot.State, Bomber: slot.Bomber, Color: slot.Color);

    // 房内有真人连线则广播，否则只回发送者（原版多处 room.uniqueClients.any() 分支的统一形态）。
    public static void BroadcastOrSend(Game.Room room, ClientSession fallback, params OutboundPacket[] packets)
    {
        if (room.UniqueClients.Any())
        {
            room.BC(packets);
        }
        else
        {
            fallback.Send(packets);
        }
    }
}
