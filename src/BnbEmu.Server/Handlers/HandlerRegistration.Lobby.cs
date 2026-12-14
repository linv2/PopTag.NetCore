using BnbEmu.Server.Handlers.Lobby;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 登录/大厅 handler 注册（根目录登录大厅类 + Lobby/），与 opcode_recv.yaml 逐项对应：
// op 0 AskFirstSession、2 AskFirstInfo、6 ReqConnectToSvr、7 OnConnEstablished、
// 9 EnterChannelStageReq、11 EnterChannelReq、15 ChannelsStateReq、18 ChatMsgReq、
// 39 Unk_39、55 StringTableRevisionReq、64 UserSimpleInfoReq、67 RoomDetailInfoReq、
// 75 CreateSessionReq、76 JoinRoomReq、77 JoinFreeSessionReq、78 StageInitReq、
// 81 JoinSessionReq、82 AJoinSessionReq、83 EnterLobbyStageReq、97 StageStateSyncReq、
// 274 Unk_274、281 Unk_281、293 Unk_293、297 RegisterSessionKey、302 UserStageSyncReq、
// 310 SelfUserInfoReq、363 ExchangeCmdReq，共 27 个。
// 集成时由 HandlerRegistration.RegisterAll 串联调用（骨架文件需给 HandlerRegistration 加 partial）。
public static partial class HandlerRegistration
{
    public static void RegisterLobbyHandlers(PacketRegistry registry, GameContext game)
    {
        registry.RegisterHandler(new AskFirstSessionHandler(game));
        registry.RegisterHandler(new AskFirstInfoHandler(game));
        registry.RegisterHandler(new ReqConnectToSvrHandler(game));
        registry.RegisterHandler(new OnConnEstablishedHandler(game));
        registry.RegisterHandler(new EnterChannelStageHandler(game));
        registry.RegisterHandler(new EnterChannelHandler(game));
        registry.RegisterHandler(new ChannelsStateHandler(game));
        registry.RegisterHandler(new ChatMsgHandler(game));
        registry.RegisterHandler(new Unk39Handler(game), "Unk_39");
        registry.RegisterHandler(new StringTableRevisionHandler(game));
        registry.RegisterHandler(new UserSimpleInfoHandler(game));
        registry.RegisterHandler(new RoomDetailInfoHandler(game));
        registry.RegisterHandler(new CreateSessionHandler(game));
        registry.RegisterHandler(new JoinRoomHandler(game));
        registry.RegisterHandler(new JoinFreeSessionHandler(game));
        registry.RegisterHandler(new StageInitHandler(game));
        registry.RegisterHandler(new JoinSessionHandler(game));
        registry.RegisterHandler(new AJoinSessionHandler(game));
        registry.RegisterHandler(new EnterLobbyStageHandler(game));
        registry.RegisterHandler(new StageStateSyncHandler(game));
        registry.RegisterHandler(new Unk274Handler(game), "Unk_274");
        registry.RegisterHandler(new Unk281Handler(game), "Unk_281");
        registry.RegisterHandler(new Unk293Handler(game), "Unk_293");
        registry.RegisterHandler(new RegisterSessionKeyHandler(game));
        registry.RegisterHandler(new UserStageSyncHandler(game));
        registry.RegisterHandler(new SelfUserInfoHandler(game));
        registry.RegisterHandler(new ExchangeCmdHandler(game));
    }
}
