using BnbEmu.Server.Configuration;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 本模块 handler 与 opcode_recv.yaml 逐项核对：登录/大厅 27 + 房间 13 + 商城 11 + 用户 9 = 60。
public sealed class HandlerRegistrationTest
{
    private static readonly (int Opcode, string Name)[] Expected =
    [
        (0, "AskFirstSession"), (2, "AskFirstInfo"), (6, "ReqConnectToSvr"),
        (7, "OnConnEstablished"), (9, "EnterChannelStageReq"), (11, "EnterChannelReq"),
        (15, "ChannelsStateReq"), (18, "ChatMsgReq"), (39, "Unk_39"),
        (55, "StringTableRevisionReq"), (64, "UserSimpleInfoReq"), (67, "RoomDetailInfoReq"),
        (75, "CreateSessionReq"), (76, "JoinRoomReq"), (77, "JoinFreeSessionReq"),
        (78, "StageInitReq"), (81, "JoinSessionReq"), (82, "AJoinSessionReq"),
        (83, "EnterLobbyStageReq"), (97, "StageStateSyncReq"), (274, "Unk_274"),
        (281, "Unk_281"), (293, "Unk_293"), (297, "RegisterSessionKey"),
        (302, "UserStageSyncReq"), (310, "SelfUserInfoReq"), (363, "ExchangeCmdReq"),
        (80, "ShopToRoomReq"), (84, "SetPlayerReadyReq"), (85, "SelectMapReq"),
        (86, "SelectColorReq"), (87, "SelectBomberReq"), (88, "AILevelChangeReq"),
        (89, "OpenCloseSlotReq"), (90, "RemovePlayerReq"), (92, "StartGameReq"),
        (102, "SetGameTypeNormalReq"), (103, "SetGameTypeModReq"),
        (105, "RespondToBanPlayerReq"), (156, "NpcEventReq"),
        (37, "ShopUserSyncReq"), (258, "ShopPackageMapReq"), (264, "UserItemListReq"),
        (267, "BuyItemReq"), (276, "ShopCatalogReq"), (277, "ChargeNxReq"),
        (278, "ShopStringTableReq"), (294, "ShopInvenSyncReq"), (315, "EnterShopReq"),
        (316, "ShopConnStateReq"), (317, "ShopSyncReq"),
        (65, "MyInfoReq"), (66, "UserRestrictReq"), (68, "UserInfoDetailReq"),
        (70, "GuildInfoReq"), (73, "UserInfoReq"), (74, "WatchUserInfoReq"),
        (273, "ChangeEquipReq"), (288, "SweetieInfoReq"), (301, "MyPageReq"),
    ];

    [Fact]
    public void AllSixtyHandlersRegisterAgainstRealOpcodeTable()
    {
        Assert.Equal(60, Expected.Length);
        var registry = new PacketRegistry(OpcodeTable.LoadFromDataDirectory());
        using var executor = new GameExecutor();
        var game = new GameContext(new AppConfig(), executor, registry);

        HandlerRegistration.RegisterLobbyHandlers(registry, game);
        HandlerRegistration.RegisterRoomHandlers(registry, game);
        HandlerRegistration.RegisterShopHandlers(registry, game);
        HandlerRegistration.RegisterUserHandlers(registry, game);

        Assert.Equal(60, registry.HandlerCount);
        foreach (var (opcode, name) in Expected)
        {
            Assert.True(registry.TryGetHandler(opcode, out var registered, out _),
                $"opcode {opcode} ({name}) 未注册");
            Assert.Equal(name, registered);
        }
    }
}
