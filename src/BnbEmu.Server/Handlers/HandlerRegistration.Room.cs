using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 房间 handler 注册（Room/），与 opcode_recv.yaml 逐项对应：
// op 80 ShopToRoomReq、84 SetPlayerReadyReq、85 SelectMapReq、86 SelectColorReq、
// 87 SelectBomberReq、88 AILevelChangeReq、89 OpenCloseSlotReq、90 RemovePlayerReq、
// 92 StartGameReq、102 SetGameTypeNormalReq、103 SetGameTypeModReq、
// 105 RespondToBanPlayerReq、156 NpcEventReq，共 13 个。
public static partial class HandlerRegistration
{
    public static void RegisterRoomHandlers(PacketRegistry registry, GameContext game)
    {
        registry.RegisterHandler(new ShopToRoomHandler(game));
        registry.RegisterHandler(new SetPlayerReadyHandler(game));
        registry.RegisterHandler(new SelectMapHandler(game));
        registry.RegisterHandler(new SelectColorHandler(game));
        registry.RegisterHandler(new SelectBomberHandler(game));
        registry.RegisterHandler(new AILevelChangeHandler(game));
        registry.RegisterHandler(new OpenCloseSlotHandler(game));
        registry.RegisterHandler(new RemovePlayerHandler(game));
        registry.RegisterHandler(new StartGameHandler(game));
        registry.RegisterHandler(new SetGameTypeNormalHandler(game));
        registry.RegisterHandler(new SetGameTypeModHandler(game));
        registry.RegisterHandler(new RespondToBanPlayerHandler(game));
        registry.RegisterHandler(new NpcEventHandler(game));
    }
}
