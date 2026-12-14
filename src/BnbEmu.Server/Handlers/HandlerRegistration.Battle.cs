using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Handlers.Battle;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 激战 + 高/低 opcode 杂项 handler 注册（209 个，占 opcode_recv.yaml 269 个 handler val 中的
// 激战 39 + 高段 125 + 低段 41 + LoginMisc 4；其余 60 个由大厅/房间/商城/用户模块注册）。
// 骨架 HandlerRegistration.RegisterAll 集成时调用 RegisterBattle 一行即可；
// 本文件以 partial 追加，不改骨架本体（骨架类需声明为 partial）。
// 命名映射：XxxRequest 依次尝试 yaml 名 XxxRequest / XxxReq / Xxx（PacketRegistry 内置），
// 仅 CoupleInfoReq2 / PeerConnectHelpReq2 两个带数字后缀的原名需显式传名。
public static partial class HandlerRegistration
{
    public static void RegisterBattle(PacketRegistry registry, GameContext game, IServiceProvider services)
    {
        var logger = services.GetService<ILoggerFactory>()
            ?.CreateLogger("BnbEmu.Server.Handlers");
        registry.RegisterHandler(new ConfirmIdHandler(game, logger)); // op 3
        registry.RegisterHandler(new NewUserConfirmIdHandler(game, logger)); // op 4
        registry.RegisterHandler(new NewUserHandler(game, logger)); // op 5
        registry.RegisterHandler(new CrashInfoHandler(game, logger)); // op 8
        registry.RegisterHandler(new DisconnectExistingHandler(game, logger)); // op 12
        registry.RegisterHandler(new SystemInfoReportHandler(game, logger)); // op 13
        registry.RegisterHandler(new MoveToChannelHandler(game, logger)); // op 14
        registry.RegisterHandler(new WhisperByNameHandler(game, logger)); // op 22
        registry.RegisterHandler(new InviteUserHandler(game, logger)); // op 23
        registry.RegisterHandler(new UnknownOp24Handler(game, logger)); // op 24
        registry.RegisterHandler(new SystemMsgHandler(game, logger)); // op 30
        registry.RegisterHandler(new EKeyCodeSubmitHandler(game, logger)); // op 32
        registry.RegisterHandler(new EKeyCipherSubmitHandler(game, logger)); // op 33
        registry.RegisterHandler(new FindIdCheckHandler(game, logger)); // op 34
        registry.RegisterHandler(new NewUserRegisterFinalHandler(game, logger)); // op 35
        registry.RegisterHandler(new NewUserRegisterHandler(game, logger)); // op 36
        registry.RegisterHandler(new QuestAcceptHandler(game, logger)); // op 43
        registry.RegisterHandler(new UnknownOp45Handler(game, logger)); // op 45
        registry.RegisterHandler(new FindPasswordHandler(game, logger)); // op 46
        registry.RegisterHandler(new CheckSsnHandler(game, logger)); // op 47
        registry.RegisterHandler(new GuildChatHandler(game, logger)); // op 48
        registry.RegisterHandler(new ContractAgreeHandler(game, logger)); // op 49
        registry.RegisterHandler(new ItemLockSetHandler(game, logger)); // op 50
        registry.RegisterHandler(new ItemLockPasswordHandler(game, logger)); // op 51
        registry.RegisterHandler(new ChangeItemLockPasswordHandler(game, logger)); // op 52
        registry.RegisterHandler(new FindItemLockPasswordHandler(game, logger)); // op 53
        registry.RegisterHandler(new UnknownOp54Handler(game, logger)); // op 54
        registry.RegisterHandler(new SelectUserHandler(game, logger)); // op 71
        registry.RegisterHandler(new SpeakerHandler(game, logger)); // op 72
        registry.RegisterHandler(new AltUserListPageHandler(game, logger)); // op 79
        registry.RegisterHandler(new BanVoteHandler(game, logger)); // op 91
        registry.RegisterHandler(new ChangeRoomNameHandler(game, logger)); // op 93
        registry.RegisterHandler(new UnknownOp94Handler(game, logger)); // op 94
        registry.RegisterHandler(new UnknownOp96Handler(game, logger)); // op 96
        registry.RegisterHandler(new UnknownOp98Handler(game, logger)); // op 98
        registry.RegisterHandler(new ExchangeActionHandler(game, logger)); // op 99
        registry.RegisterHandler(new ShopPresentPassCheckHandler(game, logger)); // op 100
        registry.RegisterHandler(new PunishUserHandler(game, logger)); // op 104
        registry.RegisterHandler(new SetBomberEventHandler(game, logger)); // op 106
        registry.RegisterHandler(new BombKickThrowHandler(game, logger)); // op 107
        registry.RegisterHandler(new BombHitHandler(game, logger)); // op 108
        registry.RegisterHandler(new PushMovableBoxHandler(game)); // op 109
        registry.RegisterHandler(new EatItemHandler(game)); // op 110
        registry.RegisterHandler(new EatObstacleHandler(game)); // op 111
        registry.RegisterHandler(new BomberActionHandler(game, logger)); // op 112
        registry.RegisterHandler(new UnknownOp113Handler(game, logger)); // op 113
        registry.RegisterHandler(new MonsterDamageHandler(game)); // op 114
        registry.RegisterHandler(new MonsterFinishHandler(game)); // op 115
        registry.RegisterHandler(new MonsterStateHandler(game)); // op 116
        registry.RegisterHandler(new MonsterAttackHandler(game)); // op 117
        registry.RegisterHandler(new RabbitCatchEventHandler(game, logger)); // op 120
        registry.RegisterHandler(new ThrowDartHandler(game, logger)); // op 121
        registry.RegisterHandler(new UnknownOp122Handler(game, logger)); // op 122
        registry.RegisterHandler(new UnknownOp123Handler(game, logger)); // op 123
        registry.RegisterHandler(new DrillHandler(game, logger)); // op 124
        registry.RegisterHandler(new DestroyBoxHandler(game)); // op 126
        registry.RegisterHandler(new StageClearAliveHandler(game, logger)); // op 127
        registry.RegisterHandler(new UnknownOp128Handler(game, logger)); // op 128
        registry.RegisterHandler(new TileLapReportHandler(game, logger)); // op 129
        registry.RegisterHandler(new BonusStageAckHandler(game, logger)); // op 130
        registry.RegisterHandler(new MonsterBoardLoadedHandler(game)); // op 131
        registry.RegisterHandler(new AirplaneDropHandler(game, logger)); // op 132
        registry.RegisterHandler(new MapScriptBombHandler(game, logger)); // op 133
        registry.RegisterHandler(new LucciTileHitHandler(game, logger)); // op 134
        registry.RegisterHandler(new UnknownOp135Handler(game, logger)); // op 135
        registry.RegisterHandler(new MonsterCreateHandler(game)); // op 136
        registry.RegisterHandler(new MonsterDestroyHandler(game)); // op 137
        registry.RegisterHandler(new UnknownOp138Handler(game, logger)); // op 138
        registry.RegisterHandler(new BombExplosionReportHandler(game, logger)); // op 139
        registry.RegisterHandler(new BattleSceneReadyHandler(game, logger)); // op 140
        registry.RegisterHandler(new MonsterDropItemHandler(game)); // op 141
        registry.RegisterHandler(new GameMsgReportHandler(game, logger)); // op 142
        registry.RegisterHandler(new UnknownOp143Handler(game, logger)); // op 143
        registry.RegisterHandler(new PlayerSlotRemoveReportHandler(game, logger)); // op 144
        registry.RegisterHandler(new BattlePlayerHitReportHandler(game, logger)); // op 145
        registry.RegisterHandler(new UnknownOp146Handler(game, logger)); // op 146
        registry.RegisterHandler(new SetEffectHandler(game)); // op 147
        registry.RegisterHandler(new PeerConnectHelpHandler2(game, logger), "PeerConnectHelpReq2"); // op 148
        registry.RegisterHandler(new SyncErrorReportHandler(game, logger)); // op 149
        registry.RegisterHandler(new PeerConnectHelpHandler(game, logger)); // op 150
        registry.RegisterHandler(new GenerateGhostHandler(game)); // op 151
        registry.RegisterHandler(new BomberEventReportHandler(game, logger)); // op 154
        registry.RegisterHandler(new MonsterLaserHandler(game)); // op 155
        registry.RegisterHandler(new HackCheckReportHandler(game, logger)); // op 157
        registry.RegisterHandler(new CreateObjHandler(game, logger)); // op 158
        registry.RegisterHandler(new DestroyObjHandler(game, logger)); // op 159
        registry.RegisterHandler(new EatBulaHandler(game, logger)); // op 160
        registry.RegisterHandler(new TakeHouseHandler(game, logger)); // op 161
        registry.RegisterHandler(new ShobuariHandler(game, logger)); // op 162
        registry.RegisterHandler(new UnknownOp163Handler(game, logger)); // op 163
        registry.RegisterHandler(new UnknownOp164Handler(game, logger)); // op 164
        registry.RegisterHandler(new BattleEventReportHandler(game, logger)); // op 165
        registry.RegisterHandler(new SyncStateSnapshotReportHandler(game, logger)); // op 166
        registry.RegisterHandler(new WelcomeTutorialTriggerHandler(game, logger)); // op 167
        registry.RegisterHandler(new MonsterKickHandler(game)); // op 168
        registry.RegisterHandler(new MonsterHitHandler(game)); // op 169
        registry.RegisterHandler(new UnknownOp170Handler(game, logger)); // op 170
        registry.RegisterHandler(new TileCoordListReportHandler(game, logger)); // op 171
        registry.RegisterHandler(new BomberActionAckHandler(game)); // op 172
        registry.RegisterHandler(new EmptySectorTilePickHandler(game, logger)); // op 173
        registry.RegisterHandler(new TileCoordReportHandler(game, logger)); // op 174
        registry.RegisterHandler(new UnknownOp175Handler(game, logger)); // op 175
        registry.RegisterHandler(new UnknownOp176Handler(game, logger)); // op 176
        registry.RegisterHandler(new ToggleStateHandler(game, logger)); // op 266
        registry.RegisterHandler(new UnknownOp268Handler(game, logger)); // op 268
        registry.RegisterHandler(new DeleteItemHandler(game, logger)); // op 269
        registry.RegisterHandler(new UnknownOp270Handler(game, logger)); // op 270
        registry.RegisterHandler(new UnknownOp271Handler(game, logger)); // op 271
        registry.RegisterHandler(new UnknownOp275Handler(game, logger)); // op 275
        registry.RegisterHandler(new PresentItemHandler(game, logger)); // op 279
        registry.RegisterHandler(new CouponRedeemHandler(game, logger)); // op 280
        registry.RegisterHandler(new ExtendItemPeriodHandler(game, logger)); // op 282
        registry.RegisterHandler(new NexonIdBindHandler(game, logger)); // op 283
        registry.RegisterHandler(new StopRollingAniHandler(game, logger)); // op 284
        registry.RegisterHandler(new UnknownOp285Handler(game, logger)); // op 285
        registry.RegisterHandler(new FxItemListSyncHandler(game, logger)); // op 287
        registry.RegisterHandler(new CoupleInfoHandler(game, logger)); // op 289
        registry.RegisterHandler(new ModifyInfoExtraHandler(game, logger)); // op 291
        registry.RegisterHandler(new CoupleInfoHandler2(game, logger), "CoupleInfoReq2"); // op 292
        registry.RegisterHandler(new UnknownOp295Handler(game, logger)); // op 295
        registry.RegisterHandler(new SendSmsHandler(game, logger)); // op 296
        registry.RegisterHandler(new DeleteSmsHandler(game, logger)); // op 298
        registry.RegisterHandler(new DeleteAllSmsHandler(game, logger)); // op 299
        registry.RegisterHandler(new UnknownOp300Handler(game, logger)); // op 300
        registry.RegisterHandler(new CoupleProposeHandler(game, logger)); // op 303
        registry.RegisterHandler(new CoupleInviteReplyHandler(game, logger)); // op 304
        registry.RegisterHandler(new LeaveCoupleHandler(game, logger)); // op 305
        registry.RegisterHandler(new GachaponRollHandler(game, logger)); // op 306
        registry.RegisterHandler(new BasketDlgCloseHandler(game, logger)); // op 307
        registry.RegisterHandler(new BuyGuildItemHandler(game, logger)); // op 308
        registry.RegisterHandler(new ShopApplyHashItemHandler(game, logger)); // op 309
        registry.RegisterHandler(new BasketBreakEggHandler(game, logger)); // op 311
        registry.RegisterHandler(new BasketInfoHandler(game, logger)); // op 312
        registry.RegisterHandler(new BasketListHandler(game, logger)); // op 313
        registry.RegisterHandler(new BasketEggFullHandler(game, logger)); // op 314
        registry.RegisterHandler(new UnknownOp319Handler(game, logger)); // op 319
        registry.RegisterHandler(new UnknownOp320Handler(game, logger)); // op 320
        registry.RegisterHandler(new UnknownOp321Handler(game, logger)); // op 321
        registry.RegisterHandler(new UnknownOp322Handler(game, logger)); // op 322
        registry.RegisterHandler(new TournamentShopHandler(game, logger)); // op 323
        registry.RegisterHandler(new UnknownOp324Handler(game, logger)); // op 324
        registry.RegisterHandler(new UserMarketItemListHandler(game, logger)); // op 325
        registry.RegisterHandler(new UserMarketRegisterItemHandler(game, logger)); // op 326
        registry.RegisterHandler(new UserMarketStopSellingHandler(game, logger)); // op 327
        registry.RegisterHandler(new UserMarketItemListByNameHandler(game, logger)); // op 328
        registry.RegisterHandler(new UserMarketBuyHandler(game, logger)); // op 329
        registry.RegisterHandler(new UserMarketBuyConfirmHandler(game, logger)); // op 330
        registry.RegisterHandler(new GuildInfoByTypeHandler(game, logger)); // op 332
        registry.RegisterHandler(new GuildMemberListHandler(game, logger)); // op 333
        registry.RegisterHandler(new GuildBoardListHandler(game, logger)); // op 334
        registry.RegisterHandler(new GuildBoardNoticeHandler(game, logger)); // op 335
        registry.RegisterHandler(new GuildMemberManageHandler(game, logger)); // op 336
        registry.RegisterHandler(new GuildJoinHandler(game, logger)); // op 337
        registry.RegisterHandler(new GuildQuitHandler(game, logger)); // op 338
        registry.RegisterHandler(new GuildCreateHandler(game, logger)); // op 339
        registry.RegisterHandler(new GuildMemberSearchHandler(game, logger)); // op 340
        registry.RegisterHandler(new GuildSearchHandler(game, logger)); // op 341
        registry.RegisterHandler(new GuildMemberListPageHandler(game, logger)); // op 342
        registry.RegisterHandler(new GuildControlMemberListHandler(game, logger)); // op 343
        registry.RegisterHandler(new GuildJoinApplicantListHandler(game, logger)); // op 344
        registry.RegisterHandler(new GuildInfoDetailHandler(game, logger)); // op 345
        registry.RegisterHandler(new GuildNameCheckHandler(game, logger)); // op 346
        registry.RegisterHandler(new GuildMemberInfoHandler(game, logger)); // op 347
        registry.RegisterHandler(new GuildInfoChangeHandler(game, logger)); // op 349
        registry.RegisterHandler(new GuildJoinWaitStatusHandler(game, logger)); // op 350
        registry.RegisterHandler(new GuildInviteHandler(game, logger)); // op 351
        registry.RegisterHandler(new GuildJoinWaitCancelHandler(game, logger)); // op 352
        registry.RegisterHandler(new GuildJoinApplicantCountHandler(game, logger)); // op 353
        registry.RegisterHandler(new GuildInviteReplyHandler(game, logger)); // op 354
        registry.RegisterHandler(new UnknownOp355Handler(game, logger)); // op 355
        registry.RegisterHandler(new UnknownOp356Handler(game, logger)); // op 356
        registry.RegisterHandler(new UnknownOp360Handler(game, logger)); // op 360
        registry.RegisterHandler(new StringCommandHandler(game, logger)); // op 361
        registry.RegisterHandler(new UnknownOp362Handler(game, logger)); // op 362
        registry.RegisterHandler(new SquareEnterHandler(game, logger)); // op 364
        registry.RegisterHandler(new SquareEnterReadyHandler(game, logger)); // op 365
        registry.RegisterHandler(new SquareLeaveHandler(game, logger)); // op 366
        registry.RegisterHandler(new SquareObjectSyncHandler(game, logger)); // op 367
        registry.RegisterHandler(new SquareObjectStateHandler(game, logger)); // op 368
        registry.RegisterHandler(new SquareChatHandler(game, logger)); // op 369
        registry.RegisterHandler(new SquareObjectRemoveHandler(game, logger)); // op 370
        registry.RegisterHandler(new SquarePlayerMoveHandler(game, logger)); // op 371
        registry.RegisterHandler(new SquarePositionHandler(game, logger)); // op 372
        registry.RegisterHandler(new SquareDominoIgniteHandler(game, logger)); // op 373
        registry.RegisterHandler(new SquareDominoPlaceHandler(game, logger)); // op 374
        registry.RegisterHandler(new UseItemType39Handler(game, logger)); // op 375
        registry.RegisterHandler(new UnknownOp376Handler(game, logger)); // op 376
        registry.RegisterHandler(new SquareHandlerHandler(game, logger)); // op 377
        registry.RegisterHandler(new SquarePlayWithYouReplyHandler(game, logger)); // op 378
        registry.RegisterHandler(new UnknownOp380Handler(game, logger)); // op 380
        registry.RegisterHandler(new UseItemType39AltHandler(game, logger)); // op 381
        registry.RegisterHandler(new UnknownOp382Handler(game, logger)); // op 382
        registry.RegisterHandler(new DualLoginPinHandler(game, logger)); // op 383
        registry.RegisterHandler(new DualLoginPin2Handler(game, logger)); // op 384
        registry.RegisterHandler(new DualLoginSubmitHandler(game, logger)); // op 385
        registry.RegisterHandler(new SquareEnterSubmitHandler(game, logger)); // op 386
        registry.RegisterHandler(new SquareLeaveReportHandler(game, logger)); // op 387
        registry.RegisterHandler(new SquareDialogHandlerHandler(game, logger)); // op 388
        registry.RegisterHandler(new SquareDialogCancelHandler(game, logger)); // op 389
        registry.RegisterHandler(new SquareTeamReportHandler(game, logger)); // op 390
        registry.RegisterHandler(new UnknownOp391Handler(game, logger)); // op 391
        registry.RegisterHandler(new UnknownOp392Handler(game, logger)); // op 392
        registry.RegisterHandler(new GuildInfoRefreshHandler(game, logger)); // op 393
        registry.RegisterHandler(new UnknownOp394Handler(game, logger)); // op 394
        registry.RegisterHandler(new UnknownOp395Handler(game, logger)); // op 395
        registry.RegisterHandler(new UnknownOp397Handler(game, logger)); // op 397
        registry.RegisterHandler(new UnknownOp398Handler(game, logger)); // op 398
        registry.RegisterHandler(new UseLevelUpTreasureHandler(game, logger)); // op 399
        registry.RegisterHandler(new TradeSubmitHandler(game, logger)); // op 400
    }
}
