using BnbEmu.Server.Protocol;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;

namespace BnbEmu.Server.Packets;

// 出站包注册表：把全部出站实体注册到 opcode_send.yaml 的名字上（集成时调用一次）。
// 覆盖 122/133：yaml 中 11 条有名无实现函数（LoginResult/NewUserResult/Whisper/SystemMsg/
// UserSimpleInfo/DoStartGame/DetonateBomb/SetEffect/StringTableInit/PackageMapInit/CartList）
// 原版亦无构造器，不虚构实体；另 2 个变体实体与已有名字同 opcode 显式映射
// （BomberTrapped→DrillResult 156、MapScriptBomb→SetBomberEvent 139），
// PracticeSetSlotAi 因大小写与 yaml 的 PracticeSetSlotAI 不同显式传名。
public static class PacketRegistration
{
    public static void RegisterAll(PacketRegistry registry)
    {
        // 根目录
        registry.RegisterSend<AskFirstInfoResultPacket>();
        registry.RegisterSend<ChangeStagePacket>();
        registry.RegisterSend<ChannelsExtraInfoPacket>();
        registry.RegisterSend<ChannelsGameStatePacket>();
        registry.RegisterSend<ChannelsInfoPacket>();
        registry.RegisterSend<ChannelsNoticePacket>();
        registry.RegisterSend<ChannelsStatePacket>();
        registry.RegisterSend<ChatMessagePacket>();
        registry.RegisterSend<ChatSystemNoticePacket>();
        registry.RegisterSend<ConnEstablishedPacket>();
        registry.RegisterSend<CurseFilterTablePacket>();
        registry.RegisterSend<DynamicMapInfoPacket>();
        registry.RegisterSend<EnterLobbyStagePacket>();
        registry.RegisterSend<FirstInfoInitPacket>();
        registry.RegisterSend<FirstInfoTailPacket>();
        registry.RegisterSend<FirstSessionNotifyPacket>();
        registry.RegisterSend<FxConfigPacket>();
        registry.RegisterSend<ItemDefPacket>();
        registry.RegisterSend<MultiServerInitPacket>();
        registry.RegisterSend<MultiServerNoticePacket>();
        registry.RegisterSend<PermissionInfoPacket>();
        registry.RegisterSend<QuestConfigTablePacket>();
        registry.RegisterSend<ResConnectToSvrPacket>();
        registry.RegisterSend<SessionInfoResultPacket>();
        registry.RegisterSend<SpeakerBroadcastPacket>();
        registry.RegisterSend<StageNoticePacket>();
        registry.RegisterSend<TeamChatMessagePacket>();
        registry.RegisterSend<Unk293Packet>();
        registry.RegisterSend<Unk78ResultPacket>();
        registry.RegisterSend<UserSimpleInfoResultPacket>();
        registry.RegisterSend<WelcomeNoticePacket>();
        // Battle
        registry.RegisterSend<BackToRoomPacket>();
        registry.RegisterSend<BombKickThrowPacket>();
        registry.RegisterSend<BomberDeathDropPacket>();
        registry.RegisterSend<BomberDeathListPacket>();
        registry.RegisterSend<BomberDiePacket>();
        registry.RegisterSend<BomberSpringJumpPacket>();
        registry.RegisterSend<BomberTrappedPacket>("DrillResult");
        registry.RegisterSend<DrillResultPacket>();
        registry.RegisterSend<DropItemWithArcPacket>();
        registry.RegisterSend<DynamicItemDropPacket>();
        registry.RegisterSend<DynamicItemTablePacket>();
        registry.RegisterSend<EatItemResultPacket>();
        registry.RegisterSend<EatObstacleResultPacket>();
        registry.RegisterSend<GameResultPacket>();
        registry.RegisterSend<GameStartMapInfoPacket>();
        registry.RegisterSend<GameStartPacket>();
        registry.RegisterSend<InitGameResultPacket>();
        registry.RegisterSend<LaunchGameStagePacket>();
        registry.RegisterSend<MapEventSyncPacket>();
        registry.RegisterSend<MapScriptBombPacket>("SetBomberEvent");
        registry.RegisterSend<MonsterBossLockedPacket>();
        registry.RegisterSend<MonsterControlPacket>();
        registry.RegisterSend<MonsterCreatePacket>();
        registry.RegisterSend<MonsterDespawnPacket>();
        registry.RegisterSend<MonsterDropItemPacket>();
        registry.RegisterSend<MonsterHealthPacket>();
        registry.RegisterSend<MonsterLaserPacket>();
        registry.RegisterSend<MonsterNextBoardPacket>();
        registry.RegisterSend<MonsterSpeedPacket>();
        registry.RegisterSend<MonsterStageEventPacket>();
        registry.RegisterSend<MovableBoxMovePacket>();
        registry.RegisterSend<ReviveBomberPacket>();
        registry.RegisterSend<SetBombStateBatchPacket>();
        registry.RegisterSend<SetBombStatePacket>();
        registry.RegisterSend<SetBomberEventPacket>();
        registry.RegisterSend<SetBomberStatePacket>();
        registry.RegisterSend<ThrowDartPacket>();
        registry.RegisterSend<TileBombExplodePacket>();
        // Lobby
        registry.RegisterSend<AutoJoinSessionResultPacket>();
        registry.RegisterSend<CreatePracticeSessionResultPacket>();
        registry.RegisterSend<CreateSessionResultPacket>();
        registry.RegisterSend<EnterSessionResultPacket>();
        registry.RegisterSend<JoinFreeSessionResultPacket>();
        registry.RegisterSend<JoinSessionResultPacket>();
        registry.RegisterSend<RoomDetailInfoPacket>();
        registry.RegisterSend<RoomListPacket>();
        registry.RegisterSend<RoomListUpdatePacket>();
        registry.RegisterSend<SelfUserInfoPacket>();
        registry.RegisterSend<SessionListPacket>();
        registry.RegisterSend<UserMarketBuyResultPacket>();
        registry.RegisterSend<UserMarketCashSyncPacket>();
        registry.RegisterSend<UserMarketChangePriceResultPacket>();
        registry.RegisterSend<UserMarketItemListPacket>();
        registry.RegisterSend<UserMarketLucciSyncPacket>();
        registry.RegisterSend<UserMarketMyItemListPacket>();
        registry.RegisterSend<UserMarketRegisterResultPacket>();
        registry.RegisterSend<UserMarketStopResultPacket>();
        // Room
        registry.RegisterSend<DoOpenCloseSlotPacket>();
        registry.RegisterSend<NpcAvailabilityPacket>();
        registry.RegisterSend<NpcEventPacket>();
        registry.RegisterSend<PracticeSetPlayerPacket>();
        registry.RegisterSend<PracticeSetSlotAiPacket>("PracticeSetSlotAI");
        registry.RegisterSend<PracticeSlotReadyPacket>();
        registry.RegisterSend<RemovePlayerPacket>();
        registry.RegisterSend<RoomNamePacket>();
        registry.RegisterSend<SelectBomberPacket>();
        registry.RegisterSend<SelectColorPacket>();
        registry.RegisterSend<SelectMapPacket>();
        registry.RegisterSend<SetPlayerPacket>();
        registry.RegisterSend<SetPlayerReadyResultPacket>();
        registry.RegisterSend<SetSlotColorPacket>();
        registry.RegisterSend<SetSlotFanfarePacket>();
        registry.RegisterSend<SetSlotStatePacket>();
        registry.RegisterSend<SlotBomberPacket>();
        registry.RegisterSend<StartGameResultPacket>();
        // Shop
        registry.RegisterSend<BuyItemResultPacket>();
        registry.RegisterSend<CashBalancePacket>();
        registry.RegisterSend<EnterShopResultPacket>();
        registry.RegisterSend<EnterShopStagePacket>();
        registry.RegisterSend<ShopCatalogPacket>();
        registry.RegisterSend<ShopPackageMapPacket>();
        registry.RegisterSend<ShopStringTablePacket>();
        registry.RegisterSend<ShopVersionPacket>();
        registry.RegisterSend<UserItemListPacket>();
        // User
        registry.RegisterSend<CoupleStateSyncPacket>();
        registry.RegisterSend<OtherUserAvatarPacket>();
        registry.RegisterSend<MyPageInfoPacket>();
        registry.RegisterSend<MyPageSlotsPacket>();
        registry.RegisterSend<UserDynamicInfoPacket>();
        registry.RegisterSend<UserDynamicInfoValuePacket>();
        registry.RegisterSend<UserInfoResultPacket>();
        registry.RegisterSend<UserInventoryInfoPacket>();
        registry.RegisterSend<UserInventoryPacket>();
        registry.RegisterSend<UserItemUpdatePacket>();
        registry.RegisterSend<UserLocationResultPacket>();
    }
}
