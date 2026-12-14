# 覆盖矩阵（源文件 → .NET 实现）

基线：linv2/BnbEmu `e5f5491`（2026-12-14）。状态口径：**已移植**（代码对照移植）／**已移植（合并）**（多源测试合并为一个目标测试文件，文件头注明对应关系）／**数据原样复制**（逐字节一致，diff 核对）／**保留（原样复制）**（tools 回归资产）／**不适用**（.NET 生态有等价承担者）／**未移植／未复制**（如实标注，不声称全部移植）。

统计（脚本生成后人工核对关键项，2026-12-14 快照）：

- 源 `src/` 共 348 文件：主代码 Kotlin 258（已移植 257、不适用 1、未移植 0）、测试 Kotlin 72（同名移植 38、合并移植 23、未移植 11）、资源 18（原样复制 16、不适用 2）。
- 目标 `src/` 281 个 .cs、`tests/` 49 个 .cs（另有骨架新增文件如 PacketReader/PacketWriter/GameExecutor/HandlerRegistration 等，无单一源文件对应）。
- 注意：handler/出站实体的显式注册（`Handlers/HandlerRegistration.cs`）与 Program 模块接线在快照时尚未完成，代码已移植 ≠ 已接线可跑，见 README「已知限制」。

## 主代码（src/main/kotlin，258 文件）

| 源文件 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `src/main/kotlin/bnbemu/Main.kt` | `src/BnbEmu.Server/Program.cs` | 已移植 | 入口改 Host/DI 装配；模块集成接线见 README 已知限制 |
| `src/main/kotlin/bnbemu/codec/Adler32.kt` | `src/BnbEmu.Server/Codec/Adler32.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/codec/CRC32.kt` | `src/BnbEmu.Server/Codec/Crc32.cs` | 已移植 | 非标准变体自研，注释注明与 BCL 差异 |
| `src/main/kotlin/bnbemu/codec/CRC8.kt` | `src/BnbEmu.Server/Codec/Crc8.cs` | 已移植 | 非标准参数自研 |
| `src/main/kotlin/bnbemu/codec/SmartStream.kt` | `src/BnbEmu.Server/Codec/SmartStream.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/codec/SsdCodec.kt` | `src/BnbEmu.Server/Codec/SsdCodec.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/AirplaneItemTable.kt` | `src/BnbEmu.Server/Data/AirplaneItemTable.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/BattleAttrCatalog.kt` | `src/BnbEmu.Server/Data/BattleAttrCatalog.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/CsysStr.kt` | `src/BnbEmu.Server/Data/CsysStr.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/DataResource.kt` | `src/BnbEmu.Server/Data/DataResource.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/FxdynMapInfo.kt` | `src/BnbEmu.Server/Data/FxdynMapInfo.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/ItemDefCatalog.kt` | `src/BnbEmu.Server/Data/ItemDefCatalog.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/LocalChineseNames.kt` | `src/BnbEmu.Server/Data/LocalChineseNames.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/MapCatalog.kt` | `src/BnbEmu.Server/Data/MapCatalog.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/MapTemplate.kt` | `src/BnbEmu.Server/Data/MapTemplate.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/MonsterStageSpec.kt` | `src/BnbEmu.Server/Data/MonsterStageSpec.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/ObjectTableCatalog.kt` | `src/BnbEmu.Server/Data/ObjectTableCatalog.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/ShopCatalogData.kt` | `src/BnbEmu.Server/Data/ShopCatalogData.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/ShopPackageData.kt` | `src/BnbEmu.Server/Data/ShopPackageData.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/data/TileInfoCatalog.kt` | `src/BnbEmu.Server/Data/TileInfoCatalog.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/AppearanceRules.kt` | `src/BnbEmu.Server/Domain/AppearanceRules.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/CharacterRules.kt` | `src/BnbEmu.Server/Domain/CharacterRules.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/EquipSlot.kt` | `src/BnbEmu.Server/Domain/EquipSlot.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/InventoryRules.kt` | `src/BnbEmu.Server/Domain/InventoryRules.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/PlayerProfile.kt` | `src/BnbEmu.Server/Domain/PlayerProfile.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/StarterKit.kt` | `src/BnbEmu.Server/Domain/StarterKit.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/domain/constants.kt` | `src/BnbEmu.Server/Domain/Constants.cs` | 已移植 | 声明顺序与原版一致 |
| `src/main/kotlin/bnbemu/gm/GmHttpServer.kt` | `src/BnbEmu.Server/Gm/GmHttpServer.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/gm/GmJson.kt` | `src/BnbEmu.Server/Gm/GmJson.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/gm/GmService.kt` | `src/BnbEmu.Server/Gm/GmService.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/handler/AskFirstInfo.kt` | `src/BnbEmu.Server/Handlers/AskFirstInfo.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/AskFirstSession.kt` | `src/BnbEmu.Server/Handlers/AskFirstSession.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/ChannelsStateReq.kt` | `src/BnbEmu.Server/Handlers/ChannelsStateReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/ChatMsgReq.kt` | `src/BnbEmu.Server/Handlers/ChatMsgReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/EnterChannelReq.kt` | `src/BnbEmu.Server/Handlers/EnterChannelReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/EnterChannelStageReq.kt` | `src/BnbEmu.Server/Handlers/EnterChannelStageReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/EnterLobbyStageReq.kt` | `src/BnbEmu.Server/Handlers/EnterLobbyStageReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/ExchangeCmdReq.kt` | `src/BnbEmu.Server/Handlers/ExchangeCmdReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpBattleHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpBattleHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpGuildHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpGuildHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpMarketHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpMarketHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpMiscHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpMiscHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpShopHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpShopHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpSocialHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpSocialHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/HighOpSquareHandlers.kt` | `src/BnbEmu.Server/Handlers/HighOpSquareHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/JoinSessionReq.kt` | `src/BnbEmu.Server/Handlers/JoinSessionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/LoginMiscHandlers.kt` | `src/BnbEmu.Server/Handlers/LoginMiscHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/LowOpChatHandlers.kt` | `src/BnbEmu.Server/Handlers/LowOpChatHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/LowOpItemLockHandlers.kt` | `src/BnbEmu.Server/Handlers/LowOpItemLockHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/LowOpLoginHandlers.kt` | `src/BnbEmu.Server/Handlers/LowOpLoginHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/LowOpMiscHandlers.kt` | `src/BnbEmu.Server/Handlers/LowOpMiscHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/OnConnEstablished.kt` | `src/BnbEmu.Server/Handlers/OnConnEstablished.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/RegisterSessionKey.kt` | `src/BnbEmu.Server/Handlers/RegisterSessionKey.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/ReqConnectToSvr.kt` | `src/BnbEmu.Server/Handlers/ReqConnectToSvr.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/StageInitReq.kt` | `src/BnbEmu.Server/Handlers/StageInitReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/StageStateSyncReq.kt` | `src/BnbEmu.Server/Handlers/StageStateSyncReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/StringTableRevisionReq.kt` | `src/BnbEmu.Server/Handlers/StringTableRevisionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/Unk_274.kt` | `src/BnbEmu.Server/Handlers/Unk_274.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/Unk_281.kt` | `src/BnbEmu.Server/Handlers/Unk_281.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/Unk_293.kt` | `src/BnbEmu.Server/Handlers/Unk_293.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/Unk_39.kt` | `src/BnbEmu.Server/Handlers/Unk_39.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/UserMapListReq.kt` | `src/BnbEmu.Server/Handlers/UserMapListReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/UserSimpleInfoReq.kt` | `src/BnbEmu.Server/Handlers/UserSimpleInfoReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/UserStageSyncReq.kt` | `src/BnbEmu.Server/Handlers/UserStageSyncReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/AirplaneDropReq.kt` | `src/BnbEmu.Server/Handlers/Battle/AirplaneDropReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BattleObjectHandlers.kt` | `src/BnbEmu.Server/Handlers/Battle/BattleObjectHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BombHitReq.kt` | `src/BnbEmu.Server/Handlers/Battle/BombHitReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BombKickThrowReq.kt` | `src/BnbEmu.Server/Handlers/Battle/BombKickThrowReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BomberActionAckReq.kt` | `src/BnbEmu.Server/Handlers/Battle/BomberActionAckReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BomberActionReq.kt` | `src/BnbEmu.Server/Handlers/Battle/BomberActionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/BomberEventReportReq.kt` | `src/BnbEmu.Server/Handlers/Battle/BomberEventReportReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/DestroyBoxReq.kt` | `src/BnbEmu.Server/Handlers/Battle/DestroyBoxReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/DrillReq.kt` | `src/BnbEmu.Server/Handlers/Battle/DrillReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/EatItemReq.kt` | `src/BnbEmu.Server/Handlers/Battle/EatItemReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/EatObstacleReq.kt` | `src/BnbEmu.Server/Handlers/Battle/EatObstacleReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/GameMsgReportReq.kt` | `src/BnbEmu.Server/Handlers/Battle/GameMsgReportReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/GenerateGhostReq.kt` | `src/BnbEmu.Server/Handlers/Battle/GenerateGhostReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/HackCheckReportReq.kt` | `src/BnbEmu.Server/Handlers/Battle/HackCheckReportReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/LucciTileHitReq.kt` | `src/BnbEmu.Server/Handlers/Battle/LucciTileHitReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/MapScriptBombReq.kt` | `src/BnbEmu.Server/Handlers/Battle/MapScriptBombReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/MonsterHandlers.kt` | `src/BnbEmu.Server/Handlers/Battle/MonsterHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/PeerConnectHelpReq.kt` | `src/BnbEmu.Server/Handlers/Battle/PeerConnectHelpReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/PushMovableBoxReq.kt` | `src/BnbEmu.Server/Handlers/Battle/PushMovableBoxReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/SetBomberEventReq.kt` | `src/BnbEmu.Server/Handlers/Battle/SetBomberEventReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/SetEffectReq.kt` | `src/BnbEmu.Server/Handlers/Battle/SetEffectReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/SyncErrorReportReq.kt` | `src/BnbEmu.Server/Handlers/Battle/SyncErrorReportReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/battle/ThrowDartReq.kt` | `src/BnbEmu.Server/Handlers/Battle/ThrowDartReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/lobby/AJoinSessionReq.kt` | `src/BnbEmu.Server/Handlers/Lobby/AJoinSessionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/lobby/CreateSessionReq.kt` | `src/BnbEmu.Server/Handlers/Lobby/CreateSessionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/lobby/JoinFreeSessionReq.kt` | `src/BnbEmu.Server/Handlers/Lobby/JoinFreeSessionReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/lobby/JoinRoomReq.kt` | `src/BnbEmu.Server/Handlers/Lobby/JoinRoomReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/lobby/RoomDetailInfoReq.kt` | `src/BnbEmu.Server/Handlers/Lobby/RoomDetailInfoReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/AILevelChangeReq.kt` | `src/BnbEmu.Server/Handlers/Room/AILevelChangeReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/GameTypeHandlers.kt` | `src/BnbEmu.Server/Handlers/Room/GameTypeHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/NpcEventReq.kt` | `src/BnbEmu.Server/Handlers/Room/NpcEventReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/OpenCloseSlotReq.kt` | `src/BnbEmu.Server/Handlers/Room/OpenCloseSlotReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/RemovePlayerReq.kt` | `src/BnbEmu.Server/Handlers/Room/RemovePlayerReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/SelectBomberReq.kt` | `src/BnbEmu.Server/Handlers/Room/SelectBomberReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/SelectColorReq.kt` | `src/BnbEmu.Server/Handlers/Room/SelectColorReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/SelectMapReq.kt` | `src/BnbEmu.Server/Handlers/Room/SelectMapReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/SetPlayerReadyReq.kt` | `src/BnbEmu.Server/Handlers/Room/SetPlayerReadyReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/ShopToRoomReq.kt` | `src/BnbEmu.Server/Handlers/Room/ShopToRoomReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/room/StartGameReq.kt` | `src/BnbEmu.Server/Handlers/Room/StartGameReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/BuyItemReq.kt` | `src/BnbEmu.Server/Handlers/Shop/BuyItemReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ChargeNxReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ChargeNxReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/EnterShopReq.kt` | `src/BnbEmu.Server/Handlers/Shop/EnterShopReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopCatalogReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopCatalogReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopConnStateReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopConnStateReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopInvenSyncReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopInvenSyncReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopPackageMapReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopPackageMapReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopStringTableReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopStringTableReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopSyncReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopSyncReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/ShopUserSyncReq.kt` | `src/BnbEmu.Server/Handlers/Shop/ShopUserSyncReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/shop/UserItemListReq.kt` | `src/BnbEmu.Server/Handlers/Shop/UserItemListReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/ChangeEquipReq.kt` | `src/BnbEmu.Server/Handlers/User/ChangeEquipReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/MyPageReq.kt` | `src/BnbEmu.Server/Handlers/User/MyPageReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/SweetieInfoReq.kt` | `src/BnbEmu.Server/Handlers/User/SweetieInfoReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/UserInfoReq.kt` | `src/BnbEmu.Server/Handlers/User/UserInfoReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/UserMiscHandlers.kt` | `src/BnbEmu.Server/Handlers/User/UserMiscHandlers.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/UserRestrictReq.kt` | `src/BnbEmu.Server/Handlers/User/UserRestrictReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/handler/user/WatchUserInfoReq.kt` | `src/BnbEmu.Server/Handlers/User/WatchUserInfoReq.cs` | 已移植 | 入站实体 + handler 同文件；注册接线见 HandlerRegistration |
| `src/main/kotlin/bnbemu/netty/BattleUdpBridge.kt` | `src/BnbEmu.Server/Networking/BattleUdpBridge.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/netty/ClientSocket.kt` | `src/BnbEmu.Server/Networking/ClientSession.cs` | 已移植 | 会话状态实体化，Send 收 OutboundPacket |
| `src/main/kotlin/bnbemu/netty/Codec.kt` | `src/BnbEmu.Server/Protocol/FrameCodec.cs` | 已移植 | 帧层；字段层拆 PacketReader/PacketWriter |
| `src/main/kotlin/bnbemu/netty/NettyServer.kt` | `src/BnbEmu.Server/Networking/TcpGameServer.cs、BattleUdpBridge.cs（UdpHandshakeServer）` | 已移植 | 拆为 TCP 服务 + UDP 握手路由，弃 Netty |
| `src/main/kotlin/bnbemu/netty/OpcodeManager.kt` | `src/BnbEmu.Server/Protocol/OpcodeTable.cs、PacketRegistry.cs` | 已移植 | ClassGraph 扫描改显式注册表 |
| `src/main/kotlin/bnbemu/netty/PKT.kt` | `src/BnbEmu.Server/Codec/BufferManipulator.cs` | 已移植 | PKT 工具改名 |
| `src/main/kotlin/bnbemu/netty/PassportServer.kt` | `src/BnbEmu.Server/Networking/PassportServer.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/netty/SimpleStream.kt` | `src/BnbEmu.Server/Codec/SimpleStream.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/packet/AskFirstInfoResult.kt` | `src/BnbEmu.Server/Packets/AskFirstInfoResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChangeStage.kt` | `src/BnbEmu.Server/Packets/ChangeStage.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChannelsExtraInfo.kt` | `src/BnbEmu.Server/Packets/ChannelsExtraInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChannelsGameState.kt` | `src/BnbEmu.Server/Packets/ChannelsGameState.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChannelsInfo.kt` | `src/BnbEmu.Server/Packets/ChannelsInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChannelsNotice.kt` | `src/BnbEmu.Server/Packets/ChannelsNotice.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChannelsState.kt` | `src/BnbEmu.Server/Packets/ChannelsState.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ChatMessage.kt` | `src/BnbEmu.Server/Packets/ChatMessage.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ConnEstablished.kt` | `src/BnbEmu.Server/Packets/ConnEstablished.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/CurseFilterTable.kt` | `src/BnbEmu.Server/Packets/CurseFilterTable.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/DynamicMapInfo.kt` | `src/BnbEmu.Server/Packets/DynamicMapInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/EnterLobbyStage.kt` | `src/BnbEmu.Server/Packets/EnterLobbyStage.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/FirstConnPackets.kt` | `src/BnbEmu.Server/Packets/FirstConnPackets.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/FirstInfoInit.kt` | `src/BnbEmu.Server/Packets/FirstInfoInit.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/FxConfig.kt` | `src/BnbEmu.Server/Packets/FxConfig.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ItemDef.kt` | `src/BnbEmu.Server/Packets/ItemDef.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/MultiServerInit.kt` | `src/BnbEmu.Server/Packets/MultiServerInit.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/MultiServerNotice.kt` | `src/BnbEmu.Server/Packets/MultiServerNotice.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/PermissionInfo.kt` | `src/BnbEmu.Server/Packets/PermissionInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/QuestConfigTable.kt` | `src/BnbEmu.Server/Packets/QuestConfigTable.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/ResConnectToSvr.kt` | `src/BnbEmu.Server/Packets/ResConnectToSvr.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/SessionInfoResult.kt` | `src/BnbEmu.Server/Packets/SessionInfoResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/StageNotice.kt` | `src/BnbEmu.Server/Packets/StageNotice.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/Unk293.kt` | `src/BnbEmu.Server/Packets/Unk293.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/UserSimpleInfoResult.kt` | `src/BnbEmu.Server/Packets/UserSimpleInfoResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/WelcomeNotice.kt` | `src/BnbEmu.Server/Packets/WelcomeNotice.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/BackToRoom.kt` | `src/BnbEmu.Server/Packets/Battle/BackToRoom.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/BombKickThrow.kt` | `src/BnbEmu.Server/Packets/Battle/BombKickThrow.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/BomberDie.kt` | `src/BnbEmu.Server/Packets/Battle/BomberDie.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/BomberTrapped.kt` | `src/BnbEmu.Server/Packets/Battle/BomberTrapped.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/DrillResult.kt` | `src/BnbEmu.Server/Packets/Battle/DrillResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/DropItemWithArc.kt` | `src/BnbEmu.Server/Packets/Battle/DropItemWithArc.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/DynamicItemDrop.kt` | `src/BnbEmu.Server/Packets/Battle/DynamicItemDrop.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/DynamicItemTable.kt` | `src/BnbEmu.Server/Packets/Battle/DynamicItemTable.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/EatItemResult.kt` | `src/BnbEmu.Server/Packets/Battle/EatItemResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/EatObstacleResult.kt` | `src/BnbEmu.Server/Packets/Battle/EatObstacleResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/GameResult.kt` | `src/BnbEmu.Server/Packets/Battle/GameResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/GameStart.kt` | `src/BnbEmu.Server/Packets/Battle/GameStart.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/GameStartMapInfo.kt` | `src/BnbEmu.Server/Packets/Battle/GameStartMapInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/InitGameResult.kt` | `src/BnbEmu.Server/Packets/Battle/InitGameResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/LaunchGameStage.kt` | `src/BnbEmu.Server/Packets/Battle/LaunchGameStage.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/MapEventSync.kt` | `src/BnbEmu.Server/Packets/Battle/MapEventSync.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/MapScriptBomb.kt` | `src/BnbEmu.Server/Packets/Battle/MapScriptBomb.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/MonsterPackets.kt` | `src/BnbEmu.Server/Packets/Battle/MonsterPackets.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/MovableBoxMove.kt` | `src/BnbEmu.Server/Packets/Battle/MovableBoxMove.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/ReviveBomber.kt` | `src/BnbEmu.Server/Packets/Battle/ReviveBomber.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/SetBombState.kt` | `src/BnbEmu.Server/Packets/Battle/SetBombState.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/SetBomberEvent.kt` | `src/BnbEmu.Server/Packets/Battle/SetBomberEvent.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/SetBomberState.kt` | `src/BnbEmu.Server/Packets/Battle/SetBomberState.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/ThrowDart.kt` | `src/BnbEmu.Server/Packets/Battle/ThrowDart.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/battle/TileBombExplode.kt` | `src/BnbEmu.Server/Packets/Battle/TileBombExplode.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/AutoJoinSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/AutoJoinSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/CreatePracticeSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/CreatePracticeSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/CreateSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/CreateSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/EnterSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/EnterSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/JoinFreeSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/JoinFreeSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/JoinSessionResult.kt` | `src/BnbEmu.Server/Packets/Lobby/JoinSessionResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/RoomDetailInfo.kt` | `src/BnbEmu.Server/Packets/Lobby/RoomDetailInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/RoomList.kt` | `src/BnbEmu.Server/Packets/Lobby/RoomList.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/RoomListUpdate.kt` | `src/BnbEmu.Server/Packets/Lobby/RoomListUpdate.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/SelfUserInfo.kt` | `src/BnbEmu.Server/Packets/Lobby/SelfUserInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/SessionList.kt` | `src/BnbEmu.Server/Packets/Lobby/SessionList.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/UserMarketItemList.kt` | `src/BnbEmu.Server/Packets/Lobby/UserMarketItemList.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/UserMarketMyItemList.kt` | `src/BnbEmu.Server/Packets/Lobby/UserMarketMyItemList.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/lobby/UserMarketResults.kt` | `src/BnbEmu.Server/Packets/Lobby/UserMarketResults.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/DoOpenCloseSlot.kt` | `src/BnbEmu.Server/Packets/Room/DoOpenCloseSlot.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/NpcEvent.kt` | `src/BnbEmu.Server/Packets/Room/NpcEvent.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/PracticeSlot.kt` | `src/BnbEmu.Server/Packets/Room/PracticeSlot.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/RemovePlayer.kt` | `src/BnbEmu.Server/Packets/Room/RemovePlayer.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/RoomName.kt` | `src/BnbEmu.Server/Packets/Room/RoomName.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SelectBomber.kt` | `src/BnbEmu.Server/Packets/Room/SelectBomber.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SelectColor.kt` | `src/BnbEmu.Server/Packets/Room/SelectColor.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SelectMap.kt` | `src/BnbEmu.Server/Packets/Room/SelectMap.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SetPlayer.kt` | `src/BnbEmu.Server/Packets/Room/SetPlayer.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SetPlayerReadyResult.kt` | `src/BnbEmu.Server/Packets/Room/SetPlayerReadyResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SetSlotState.kt` | `src/BnbEmu.Server/Packets/Room/SetSlotState.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/SlotBomber.kt` | `src/BnbEmu.Server/Packets/Room/SlotBomber.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/room/StartGameResult.kt` | `src/BnbEmu.Server/Packets/Room/StartGameResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/BuyItemResult.kt` | `src/BnbEmu.Server/Packets/Shop/BuyItemResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/CashBalance.kt` | `src/BnbEmu.Server/Packets/Shop/CashBalance.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/EnterShopResult.kt` | `src/BnbEmu.Server/Packets/Shop/EnterShopResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/EnterShopStage.kt` | `src/BnbEmu.Server/Packets/Shop/EnterShopStage.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/ShopCatalog.kt` | `src/BnbEmu.Server/Packets/Shop/ShopCatalog.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/ShopPackageMap.kt` | `src/BnbEmu.Server/Packets/Shop/ShopPackageMap.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/ShopStringTable.kt` | `src/BnbEmu.Server/Packets/Shop/ShopStringTable.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/ShopVersion.kt` | `src/BnbEmu.Server/Packets/Shop/ShopVersion.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/shop/UserItemList.kt` | `src/BnbEmu.Server/Packets/Shop/UserItemList.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/CoupleStateSync.kt` | `src/BnbEmu.Server/Packets/User/CoupleStateSync.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/MyPageInfo.kt` | `src/BnbEmu.Server/Packets/User/MyPageInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/MyPageSlots.kt` | `src/BnbEmu.Server/Packets/User/MyPageSlots.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserDynamicInfo.kt` | `src/BnbEmu.Server/Packets/User/UserDynamicInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserDynamicInfoValue.kt` | `src/BnbEmu.Server/Packets/User/UserDynamicInfoValue.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserInfoResult.kt` | `src/BnbEmu.Server/Packets/User/UserInfoResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserInventory.kt` | `src/BnbEmu.Server/Packets/User/UserInventory.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserInventoryInfo.kt` | `src/BnbEmu.Server/Packets/User/UserInventoryInfo.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserItemUpdate.kt` | `src/BnbEmu.Server/Packets/User/UserItemUpdate.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/packet/user/UserLocationResult.kt` | `src/BnbEmu.Server/Packets/User/UserLocationResult.cs` | 已移植 | 出站实体化（sealed record + Write） |
| `src/main/kotlin/bnbemu/repository/InMemoryPlayerRepository.kt` | `src/BnbEmu.Server/Persistence/InMemoryPlayerRepository.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/repository/MarketRepository.kt` | `src/BnbEmu.Server/Persistence/MarketRepository.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/repository/PlayerRepository.kt` | `src/BnbEmu.Server/Persistence/IPlayerRepository.cs` | 已移植 | 接口 + Sqlite/InMemory 两实现 |
| `src/main/kotlin/bnbemu/repository/SqlitePlayerRepository.kt` | `src/BnbEmu.Server/Persistence/SqlitePlayerRepository.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/BattleConfig.kt` | `src/BnbEmu.Server/Configuration/AppConfig.cs` | 已移植 | 并入配置（BattleConfig/SimConfig） |
| `src/main/kotlin/bnbemu/server/BattleSession.kt` | `src/BnbEmu.Server/Game/BattleSession.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/ChatDebugCommands.kt` | `src/BnbEmu.Server/Game/ChatDebugCommands.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/LobbyPeriodicPush.kt` | `src/BnbEmu.Server/Game/LobbyPeriodicPush.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/LobbyRooms.kt` | `src/BnbEmu.Server/Game/LobbyRooms.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/MapItemGenerator.kt` | `src/BnbEmu.Server/Game/MapItemGenerator.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/MonsterBattleController.kt` | `src/BnbEmu.Server/Game/MonsterBattleController.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/Room.kt` | `src/BnbEmu.Server/Game/Room.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/RoomEntryChain.kt` | `src/BnbEmu.Server/Game/RoomEntryChain.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/RoomJoin.kt` | `src/BnbEmu.Server/Game/RoomJoin.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/Slot.kt` | `src/BnbEmu.Server/Game/Slot.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BasicBotBrain.kt` | `src/BnbEmu.Server/Game/Bot/BasicBotBrain.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BotActiveItemPlanner.kt` | `src/BnbEmu.Server/Game/Bot/BotActiveItemPlanner.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BotBoxPushPlanner.kt` | `src/BnbEmu.Server/Game/Bot/BotBoxPushPlanner.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BotContracts.kt` | `src/BnbEmu.Server/Game/Bot/BotContracts.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BotDriver.kt` | `src/BnbEmu.Server/Game/Bot/BotDriver.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/BotSpaceTimeGrid.kt` | `src/BnbEmu.Server/Game/Bot/BotSpaceTimeGrid.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/DummyBotBrain.kt` | `src/BnbEmu.Server/Game/Bot/DummyBotBrain.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/bot/TacticalBotBrain.kt` | `src/BnbEmu.Server/Game/Bot/TacticalBotBrain.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/sim/BattleSimulation.kt` | `src/BnbEmu.Server/Game/Sim/BattleSimulation.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/sim/SimBoard.kt` | `src/BnbEmu.Server/Game/Sim/SimBoard.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/server/sim/SimTypes.kt` | `src/BnbEmu.Server/Game/Sim/SimTypes.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/service/MarketService.kt` | `src/BnbEmu.Server/Services/MarketService.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/service/PlayerService.kt` | `src/BnbEmu.Server/Services/PlayerService.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/utils/ColorConsoleWriter.kt` | `—` | 不适用 | 控制台着色由 Microsoft.Extensions.Logging 承担 |
| `src/main/kotlin/bnbemu/utils/ServerConfig.kt` | `src/BnbEmu.Server/Configuration/AppConfig.cs、ConfigLoader.cs、ServerConstants.cs` | 已移植 | 拆配置模型/加载/常量三文件 |
| `src/main/kotlin/bnbemu/utils/headless/BattleGymEnv.kt` | `src/BnbEmu.Server/Game/Headless/BattleGymEnv.cs` | 已移植 |  |
| `src/main/kotlin/bnbemu/utils/headless/HeadlessMatchRunner.kt` | `src/BnbEmu.Server/Game/Headless/HeadlessMatchRunner.cs` | 已移植 |  |

## 测试（src/test/kotlin，72 文件）

原版基线实测 576 项（544 过/17 失败/15 错误），失败主因是仓库缺 `cap/*.bin` 抓包资产；.NET 版依赖 cap 的黄金断言同样缺资产，未移植项多与此相关。测试数量口径不同（xUnit Theory 展开、合并文件），不以文件数冒充用例数。

| 源文件 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `src/test/kotlin/bnbemu/CaptureFixtures.kt` | `—` | 未移植 | cap 抓包夹具，cap/*.bin 资产不在仓库内，未移植 |
| `src/test/kotlin/bnbemu/bot/BattleUdpCodecTest.kt` | `tests/BnbEmu.Server.Tests/Networking/BattleUdpCodecTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/BotActiveItemTest.kt` | `tests/BnbEmu.Server.Tests/Game/BotActiveItemTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/BotAiComparisonTest.kt` | `tests/BnbEmu.Server.Tests/Game/BotAiComparisonTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/BotPushMovableBoxTest.kt` | `tests/BnbEmu.Server.Tests/Game/BotPushMovableBoxTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/BotWorldInteractionTest.kt` | `tests/BnbEmu.Server.Tests/Game/BotWorldInteractionTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/MapItemGeneratorTest.kt` | `tests/BnbEmu.Server.Tests/Game/MapItemGeneratorTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/bot/NormalPvpBotTest.kt` | `tests/BnbEmu.Server.Tests/Game/NormalPvpBotTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/data/map/MapCatalogTest.kt` | `tests/BnbEmu.Server.Tests/Data/MapCatalogTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/data/map/TileInfoAndMapTemplateTest.kt` | `tests/BnbEmu.Server.Tests/Data/TileInfoAndMapTemplateTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/domain/CharacterRulesTest.kt` | `tests/BnbEmu.Server.Tests/Domain/CharacterRulesTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/gm/GmConsoleTest.kt` | `tests/BnbEmu.Server.Tests/Gm/GmConsoleTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/headless/HeadlessAndGymTest.kt` | `tests/BnbEmu.Server.Tests/Game/HeadlessAndGymTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/AiBattleModeTest.kt` | `—` | 未移植 | 未逐项移植（Bot 行为由 Game/Bot* 测试部分覆盖） |
| `src/test/kotlin/bnbemu/netty/AirplaneDropTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/BackToRoomTest.kt` | `—` | 未移植 | 未逐项移植（回房链在 GameCoreTest 有一条断言） |
| `src/test/kotlin/bnbemu/netty/BackgroundEquipTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BackgroundEquipTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/BattleSessionLifecycleTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/BattleUdpBridgeTest.kt` | `—` | 未移植 | 未逐项移植（UDP 编解码由 BattleUdpCodecTest 覆盖，中继行为未覆盖） |
| `src/test/kotlin/bnbemu/netty/BombHitReqTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/BombMoveTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/CharSelectSyncTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/CharSelectSyncTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/ChatMessageTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/ChatMessageTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/ChinaLoginTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/ChinaLoginTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/ChineseNamesTest.kt` | `tests/BnbEmu.Server.Tests/Data/ChineseNamesTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/CodecTest.kt` | `tests/BnbEmu.Server.Tests/Protocol/CodecTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/CsysStrPacketTest.kt` | `tests/BnbEmu.Server.Tests/Data/CsysStrPacketTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/DartDetonationTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/EnterSessionResultTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/FxdynMapInfoPacketTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/GameOverTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/GameStartMapInfoTest.kt` | `—` | 未移植 | 未逐项移植（依赖 cap 黄金文件） |
| `src/test/kotlin/bnbemu/netty/GameStartTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/HexDumpTest.kt` | `—` | 未移植 | 未移植（原 HexDump 调试工具无对应实现） |
| `src/test/kotlin/bnbemu/netty/HighOpHandlerCompletionTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/HighOpHandlerCompletionTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/JoinFreeSessionReqTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/RoomFlowTest.cs` | 已移植（合并） | 合并移植：建房/入座/错密拒绝/快速加入 |
| `src/test/kotlin/bnbemu/netty/JoinRoomReqTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/RoomFlowTest.cs` | 已移植（合并） | 合并移植：建房/入座/错密拒绝/快速加入 |
| `src/test/kotlin/bnbemu/netty/LobbyPeriodicPushTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/LobbyReturnTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/LobbyReturnTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/LobbyRoomSyncTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/RoomFlowTest.cs` | 已移植（合并） | 合并移植：建房/入座/错密拒绝/快速加入 |
| `src/test/kotlin/bnbemu/netty/LowOpHandlerCompletionTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/LowOpHandlerCompletionTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/MapEventSyncTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/MapScriptBombTest.kt` | `—` | 未移植 | 未逐项移植 |
| `src/test/kotlin/bnbemu/netty/MonsterBattleTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/MultiRoomLifecycleTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/MultiServerInitTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/MyPageSlotsTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/MyPageTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/MyPageTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/NamedHandlerCompletionTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/NamedHandlerCompletionTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/OnConnEstablishedTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/OnConnEstablishedTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/PassportTest.kt` | `tests/BnbEmu.Server.Tests/Networking/PassportTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/PracticeSetPlayerTest.kt` | `—` | 未移植 | 未逐项移植 |
| `src/test/kotlin/bnbemu/netty/PushMovableBoxTest.kt` | `—` | 未移植 | 未逐项移植（bot 版 BotPushMovableBoxTest 已移植，netty 集成版未移植） |
| `src/test/kotlin/bnbemu/netty/RegisterSessionKeyTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/RegisterSessionKeyTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/RemoteBombTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/RoomActorContractTest.kt` | `—` | 未移植 | 未逐项移植（Room 串行契约改 GameExecutor，未单独成测） |
| `src/test/kotlin/bnbemu/netty/RoomDetailInfoTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/RoomDetailInfoTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/RoomLifecycleTest.kt` | `tests/BnbEmu.Server.Tests/Game/GameCoreTest.cs` | 已移植（合并） | 合并移植：核心状态机断言；handler 层流程由 Handlers 测试覆盖 |
| `src/test/kotlin/bnbemu/netty/RoomListTest.kt` | `tests/BnbEmu.Server.Tests/Packets/PacketBodyTest.cs` | 已移植（合并） | 合并移植：出站包体断言；cap 黄金文件缺失时相关断言跳过 |
| `src/test/kotlin/bnbemu/netty/SelectMapTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/SelectMapTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/SelfUserInfoTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/SelfUserInfoTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/SetBomberEventTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/netty/SetPlayerReadyTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/SetPlayerReadyTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/SetPlayerTest.kt` | `—` | 未移植 | 未逐项移植（依赖 cap 黄金文件，29 项） |
| `src/test/kotlin/bnbemu/netty/ShopTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/ShopTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/netty/ThrowDartReqTest.kt` | `tests/BnbEmu.Server.Tests/Handlers/BattleHandlerDecodeTest.cs` | 已移植（合并） | 合并移植：handler/实体解码与 opcode 绑定断言；棋盘推进集成断言不在此重复 |
| `src/test/kotlin/bnbemu/repository/SqlitePlayerRepositoryTest.kt` | `tests/BnbEmu.Server.Tests/Persistence/SqlitePlayerRepositoryTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/service/MarketServiceTest.kt` | `tests/BnbEmu.Server.Tests/Services/MarketServiceTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/service/PlayerServiceTest.kt` | `tests/BnbEmu.Server.Tests/Services/PlayerServiceTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/sim/BattleSimulationTest.kt` | `tests/BnbEmu.Server.Tests/Game/BattleSimulationTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/sim/BotRideActionTest.kt` | `tests/BnbEmu.Server.Tests/Game/BotRideActionTest.cs` | 已移植 | 同名 xUnit 测试类 |
| `src/test/kotlin/bnbemu/sim/SimBoardTest.kt` | `tests/BnbEmu.Server.Tests/Game/SimBoardTest.cs` | 已移植 | 同名 xUnit 测试类 |

## 资源（src/main/resources + src/test/resources，18 文件）

| 源文件 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `src/main/resources/data/airdrop_items.json` | `data/data/airdrop_items.json` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/data/client_fx_map_order.txt` | `data/data/client_fx_map_order.txt` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/data/fxdynmapinfo.json` | `data/data/fxdynmapinfo.json` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/data/item_def.json` | `data/data/item_def.json` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/data/shop_catalog.json` | `data/data/shop_catalog.json` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/data/shop_packages.json` | `data/data/shop_packages.json` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/gm/index.html` | `data/gm/index.html` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-donor-item-names.tsv` | `data/localization/zh-CN-donor-item-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-fish-item-names.tsv` | `data/localization/zh-CN-fish-item-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-item-names.tsv` | `data/localization/zh-CN-item-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-map-names.tsv` | `data/localization/zh-CN-map-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-official-item-names.tsv` | `data/localization/zh-CN-official-item-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN-shop-names.tsv` | `data/localization/zh-CN-shop-names.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/localization/zh-CN.tsv` | `data/localization/zh-CN.tsv` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/opcode_recv.yaml` | `data/opcode_recv.yaml` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/opcode_send.yaml` | `data/opcode_send.yaml` | 数据原样复制 | 与源逐字节一致（diff 核对） |
| `src/main/resources/tinylog.properties` | `—` | 不适用 | tinylog 日志配置，.NET 版用 Microsoft.Extensions.Logging |
| `src/test/resources/tinylog.properties` | `—` | 不适用 | tinylog 测试日志配置 |

## tools/（41 文件）

分类：replay 回归保留（原样复制）／client patch 脚本（改 CA.exe，与服务端语言无关，未复制）／data 构建脚本（产物已随 data/、resource/ 复制，脚本未复制）／一次性研究脚本（抓包提取与逆向，结论已沉淀进代码注释与 docs/，未复制）。未复制脚本仍可在源仓库 linv2/BnbEmu 基线取用。

| 源文件 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `tools/replay_test.py` | `tools/replay_test.py` | 保留（原样复制） | replay 回归：真实 C→S 字节回放 3838，验帧格式/握手链 |
| `tools/replay_passport.py` | `tools/replay_passport.py` | 保留（原样复制） | replay 回归：passport 47611 帧回放；依赖 cap/ 资产（缺失，见 README） |
| `tools/replay_first_cs.bin` | `tools/replay_first_cs.bin` | 保留（原样复制） | replay 样本字节 |
| `tools/replay_login_cs.bin` | `tools/replay_login_cs.bin` | 保留（原样复制） | replay 样本字节 |
| `tools/replay_enter_cs.bin` | `tools/replay_enter_cs.bin` | 保留（原样复制） | replay 样本字节 |
| `tools/replay_connect_cs.bin` | `tools/replay_connect_cs.bin` | 保留（原样复制） | replay 样本字节 |
| `tools/decode_final.py` | `tools/decode_final.py` | 保留（原样复制） | 协议解码器，replay/test 脚本的依赖库 |
| `tools/test_ai_sync.py` | `tools/test_ai_sync.py` | 保留（原样复制） | 局内 AI 放泡/引爆同步回归（需先起服） |
| `tools/test_bomb_explosion.py` | `tools/test_bomb_explosion.py` | 保留（原样复制） | 水泡放置/爆炸广播回归（需先起服） |
| `tools/test_room_select_bomber.py` | `tools/test_room_select_bomber.py` | 保留（原样复制） | 房间切换角色 op87→op105 回归（需先起服） |
| `tools/test_udp_handshake.py` | `tools/test_udp_handshake.py` | 保留（原样复制） | UDP 握手探测回归（需先起服） |
| `tools/test_gameplay_events.py` | `—` | 未复制 | 局内核心玩法事件回归；未随附（与 test_bomb_explosion 等重叠），需要时从源仓库取 |
| `tools/client/patch_ai_die.py` | `—` | 未复制（客户端补丁） | AI 阵亡上报补丁；改客户端二进制，与服务端移植无关 |
| `tools/client/patch_char_mask.py` | `—` | 未复制（客户端补丁） | 角色 id 掩码 3 位改 5 位补丁 |
| `tools/client/patch_crash_dir.py` | `—` | 未复制（客户端补丁） | 崩溃日志目录重定向补丁 |
| `tools/client/patch_ip.py` | `—` | 未复制（客户端补丁） | 客户端服务器 IP 批量替换补丁 |
| `tools/client/patch_no_help2.py` | `—` | 未复制（客户端补丁） | 禁用被困提示音补丁 |
| `tools/client/patch_noadmin.py` | `—` | 未复制（客户端补丁） | 去除管理员权限补丁 |
| `tools/client/patch_practice_camp.py` | `—` | 未复制（客户端补丁） | 解除练习模式 Camp 主题排除补丁 |
| `tools/client/patch_reg_key.py` | `—` | 未复制（客户端补丁） | 注册表根键 HKLM→HKCU 补丁 |
| `tools/client/patch_shop_char.py` | `—` | 未复制（客户端补丁） | 商城选角接受 0..31 补丁 |
| `tools/data/build_fxdynmapinfo.py` | `—` | 未复制（数据构建） | 生成 fxdynmapinfo.json；产物已在 data/data/ |
| `tools/data/convert_cn_maps.py` | `—` | 未复制（数据构建） | 国服地图转换合并进 fx.idx/idd；产物已在 resource/ |
| `tools/data/idd_build.py` | `—` | 未复制（数据构建） | 解包目录重打 IDX/IDD |
| `tools/data/idd_extract.py` | `—` | 未复制（数据构建） | IDX/IDD 解包 |
| `tools/data/mapgroup_codec.py` | `—` | 未复制（数据构建） | MapGroup.bin↔JSON 编解码 |
| `tools/decode_op198.py` | `—` | 一次性研究脚本 | op198 与 op200/op413 交叉比对 |
| `tools/decrypt_attr.py` | `—` | 一次性研究脚本 | Attr 解密试钥 |
| `tools/decrypt_item_attr.py` | `—` | 一次性研究脚本 | ItemAttr 解密分析 |
| `tools/dump_flow.py` | `—` | 一次性研究脚本 | 抓包时序交错输出 |
| `tools/extract_channel_flow.py` | `—` | 一次性研究脚本 | 进频道连接 S→C 载荷提取 |
| `tools/extract_login_flow.py` | `—` | 一次性研究脚本 | 登录连接推送载荷提取 |
| `tools/extract_op75.py` | `—` | 一次性研究脚本 | 练习房 op75 提取 |
| `tools/extract_passport.py` | `—` | 一次性研究脚本 | passport 流原始字节提取 |
| `tools/gen_op65_poshevie.py` | `—` | 一次性研究脚本 | 生成注入 Posh Evie 的 op65 目录包 |
| `tools/parse_bomber_attr.py` | `—` | 一次性研究脚本 | BomberAttr 解析 |
| `tools/parse_op198.py` | `—` | 一次性研究脚本 | op198 字段解析 |
| `tools/recon_dispatch.py` | `—` | 一次性研究脚本 | CA.exe 分发器侦察 |
| `tools/rev_ca.py` | `—` | 一次性研究脚本 | CA.exe 逆向辅助 |
| `tools/update_unk65.py` | `—` | 一次性研究脚本 | op65 未知字段更新 |
| `tools/vtable_slot.py` | `—` | 一次性研究脚本 | 虚表槽位定位 |

## launcher/（54 文件）

| 源 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `launcher/`（BnbLauncher + README.md/build.cmd/latest.json/.gitignore） | `launcher/` | 已适配移植 | C# WPF 升 net10.0-windows，JDK/Maven 改 DotNetProvisioner + dotnet publish + 运行发布产物，默认仓库改 linv2/PopTag.NetCore；Linux EnableWindowsTargeting 构建 0 警告 0 错误，Windows 实机未验证 |

## resource/（750 文件）

| 源 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `resource/fx/**`（750 文件，服务端读取的 Map/Attr/ObjectTable/TileInfo 子集） | `resource/fx/**` | 数据原样复制 | 与源逐字节一致（diff -r 无差异） |

## docs/ 与仓库根文件

| 源文件 | 目标 | 状态 | 说明 |
|---|---|---|---|
| `docs/agents-notes-battle.md` | `docs/agents-notes-battle.md` | 数据原样复制 | 协议逆向笔记 |
| `docs/agents-notes-equip.md` | `docs/agents-notes-equip.md` | 数据原样复制 | 同上 |
| `docs/agents-notes-lobby.md` | `docs/agents-notes-lobby.md` | 数据原样复制 | 同上 |
| `docs/agents-notes-room.md` | `docs/agents-notes-room.md` | 数据原样复制 | 同上 |
| `docs/agents-notes-shop.md` | `docs/agents-notes-shop.md` | 数据原样复制 | 同上 |
| `docs/architecture.md` | `docs/architecture.md` | 数据原样复制 | 原版架构文档（Kotlin 版，.NET 版见 architecture-dotnet.md） |
| `docs/bot-ai-architecture.md` | `docs/bot-ai-architecture.md` | 数据原样复制 | Bot AI 架构笔记 |
| `docs/client/ca-debugging-tips.md` | `docs/client/ca-debugging-tips.md` | 数据原样复制 | 客户端调试笔记 |
| `docs/client/ca-reverse-engineering-guide.md` | `docs/client/ca-reverse-engineering-guide.md` | 数据原样复制 | 客户端逆向指南 |
| `docs/client/client-server-address.md` | `docs/client/client-server-address.md` | 数据原样复制 | 客户端服务器地址说明 |
| `docs/client/ssd-file.md` | `docs/client/ssd-file.md` | 数据原样复制 | SSD 文件格式说明 |
| `AGENTS.md` | `docs/source-agents-notes.md` | 数据原样复制 | 协议逆向结论权威参照，改名归档 |
| `README.md` | `README.md` | 已移植 | 重写为 .NET 版中文说明 |
| `Config.yaml` | `Config.yaml` | 数据原样复制 | 键完全兼容；gm.token 为空（推送版） |
| `LICENSE` | `LICENSE` | 数据原样复制 | 沿用原版 |
| `pom.xml` | `BnbEmu.slnx` + `*.csproj` + `global.json` | 不适用 | Maven 构建改 .NET SDK |
| `CONTRIBUTING.md` | — | 未复制 | 原版贡献指南，未随附 |
| `MULTIPLAYER_CHECKLIST.md` | — | 未复制 | 原版联机清单，未随附 |
| `.github/`、`.idea/`、`.gitattributes` | — | 不适用 | 原版 CI/IDE 配置未随附；.NET 版 CI 未建 |
| — | `docs/coverage-matrix.md` | 新增 | 本文件 |
| — | `docs/architecture-dotnet.md` | 新增 | .NET 版架构与差异清单 |
| — | `Dockerfile`、`docker-compose.yml` | 新增 | 容器部署（镜像构建未验证） |
