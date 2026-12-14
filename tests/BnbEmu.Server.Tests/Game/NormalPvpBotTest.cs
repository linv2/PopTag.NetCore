// 移植自 BnbEmu test/kotlin/bnbemu/bot/NormalPvpBotTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
// 装配对照：EmbeddedChannel+ClientSocket -> BotRoomContext（TestClientSession 记录包实体）；
// opcode 字节断言改为包实体类型/字段断言，op 号在注释中标注。
using BnbEmu.Server.Data;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Sim;
using BnbEmu.Server.Handlers.Battle;
using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

public sealed class NormalPvpBotTest
{
    // 原测试：normal PvP room initializes empty open slots without client AI and emits no op103
    [Fact]
    public void NormalPvPRoomInitializesEmptyOpenSlotsWithoutClientAIAndEmitsNoOp103()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Arena 1");
        var packets = ctx.Drain();

        Assert.Equal(RoomMode.NormalPvp, room.Mode);
        Assert.IsType<SlotOccupant.Human>(room.Slots[0].Occupant);
        Assert.Equal(SlotFlag.Chief, room.Slots[0].State);
        for (var i = 1; i <= 7; i++)
        {
            Assert.IsType<SlotOccupant.Empty>(room.Slots[i].Occupant);
            Assert.Equal(0, room.Slots[i].State);
        }

        Assert.Contains(packets, p => p is EnterSessionResultPacket); // op 83
        Assert.Contains(packets, p => p is SetPlayerPacket); // op 100
        Assert.DoesNotContain(packets, p => p is PracticeSetSlotAiPacket); // 普通 PvP 房绝不发 op 103
    }

    // 原测试：addServerBot, OpenCloseSlotReq kick and chat !bot commands synchronize room packets
    [Fact]
    public void AddServerBotOpenCloseSlotReqKickAndChatBotCommandsSynchronizeRoomPackets()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Bot Lobby");
        ctx.Drain();

        // 添加 1 名服务端 Bot：自动选对抗色、自动准备、发 op 106/100/104(3B)/105/102（不发 op 103）
        var botSlot = ctx.OnGame(() => room.AddServerBot());
        Assert.Equal(1, botSlot);
        var botOcc = room.Slots[1].BotOccupant;
        Assert.NotNull(botOcc);
        Assert.Equal(SlotFlag.Ready, room.Slots[1].State);
        Assert.NotEqual(room.Slots[0].Color, room.Slots[1].Color);

        var addPkts = ctx.Drain();
        Assert.Equal(
            new[]
            {
                typeof(PracticeSlotReadyPacket), typeof(SetPlayerPacket), typeof(SelectColorPacket),
                typeof(SlotBomberPacket), typeof(SetPlayerReadyResultPacket),
            },
            addPkts.Select(p => p.GetType()).ToArray());
        Assert.True(addPkts.OfType<SelectColorPacket>().Single().Extended,
            "Normal PvP SelectColor uses 3B extended format");

        // 房主点 op 89 关闭已有 Bot 的槽位：发 op 101 RemovePlayer + op 106 解锁
        ctx.Handle(new OpenCloseSlotHandler(ctx.Game), new OpenCloseSlotRequest(SlotIdx: 1, Action: 1));
        Assert.IsType<SlotOccupant.Empty>(room.Slots[1].Occupant);
        var kickPkts = ctx.Drain();
        Assert.Equal(
            new[] { typeof(RemovePlayerPacket), typeof(PracticeSlotReadyPacket) },
            kickPkts.Select(p => p.GetType()).ToArray());
        var kick = kickPkts.OfType<RemovePlayerPacket>().Single();
        Assert.Equal(1, kick.SlotId);
        Assert.Equal(botOcc!.Profile.UserId, kick.UserId);
        Assert.True(kick.Banned);

        // 点空槽关闭/开放：纯开关槽位，绝不填 ClientAi
        ctx.Handle(new OpenCloseSlotHandler(ctx.Game), new OpenCloseSlotRequest(SlotIdx: 2, Action: 1));
        Assert.IsType<SlotOccupant.Empty>(room.Slots[2].Occupant);
        Assert.Equal(SlotFlag.Closed, room.Slots[2].State);
        Assert.Equal(
            new[] { typeof(PracticeSlotReadyPacket) },
            ctx.Drain().Select(p => p.GetType()).ToArray());

        // !bot add 调试命令集成
        Assert.True(ctx.OnGame(() => ChatDebugCommands.Dispatch(ctx.Game, ctx.Session, "!bot add 2")));
        var bot1 = room.Slots[1].BotOccupant;
        var bot3 = room.Slots[3].BotOccupant;
        Assert.NotNull(bot1);
        Assert.NotNull(bot3); // 槽 2 封闭，自动跳过填到槽 3
        ctx.Drain();

        // !bot kick 命令已移除，不会踢掉 Bot
        Assert.True(ctx.OnGame(() => ChatDebugCommands.Dispatch(ctx.Game, ctx.Session, "!bot kick 3")));
        Assert.NotNull(room.Slots[3].BotOccupant); // !bot kick 已由客户端 op 90 踢人替代
        ctx.Drain();

        // 客户端直接发 C→S op 90 HostAskBanPlayerReq（使用实测抓包字节 96 C7 E8 37 5A = userId 900002, bySuperChief=0）
        var reader = new PacketReader(new byte[] { 0x96, 0xC7, 0xE8, 0x37, 0x5A });
        var rawKick = RemovePlayerRequest.Parse(ref reader);
        Assert.Equal(bot1!.Profile.UserId, rawKick.TargetUserId);
        Assert.Equal(0, rawKick.BySuperChief);
        ctx.Handle(new RemovePlayerHandler(ctx.Game), rawKick);
        Assert.IsType<SlotOccupant.Empty>(room.Slots[1].Occupant);
        var op90Pkts1 = ctx.Drain();
        Assert.Equal(
            new[] { typeof(RemovePlayerPacket) },
            op90Pkts1.Select(p => p.GetType()).ToArray());
        var remove1 = op90Pkts1.OfType<RemovePlayerPacket>().Single();
        Assert.Equal(1, remove1.SlotId);
        Assert.Equal(bot1.Profile.UserId, remove1.UserId);
        Assert.False(remove1.Banned); // bySuperChief = 0

        // 超级房主踢人 (bySuperChief = 1) -> S→C op 101 banned = 1
        ctx.Handle(new RemovePlayerHandler(ctx.Game),
            new RemovePlayerRequest(bot3!.Profile.UserId, BySuperChief: 1));
        Assert.IsType<SlotOccupant.Empty>(room.Slots[3].Occupant);
        var op90Pkts2 = ctx.Drain();
        Assert.Equal(
            new[] { typeof(RemovePlayerPacket) },
            op90Pkts2.Select(p => p.GetType()).ToArray());
        var remove3 = op90Pkts2.OfType<RemovePlayerPacket>().Single();
        Assert.Equal(3, remove3.SlotId);
        Assert.Equal(bot3.Profile.UserId, remove3.UserId);
        Assert.True(remove3.Banned);
    }

    // 原测试：normal PvP StartGameReq validates readiness and teams, then emits multi-slot SetPlayer and UDP endpoints
    [Fact]
    public void NormalPvPStartGameReqValidatesReadinessAndTeamsThenEmitsMultiSlotSetPlayerAndUDPEndpoints()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Start Check");
        ctx.Drain();

        // 1) 只有 1 人 -> 拒绝 (code=3)
        ctx.SendStartGame();
        var outPkts = ctx.Drain();
        Assert.Equal(
            new[] { typeof(StartGameResultPacket) },
            outPkts.Select(p => p.GetType()).ToArray());
        Assert.Equal(Room.StartErrNeedMorePlayers,
            outPkts.OfType<StartGameResultPacket>().Single().Code);
        Assert.Null(room.Battle);

        // 2) 加入 Bot 但取消准备 -> 拒绝 (code=2)
        var botSlot = ctx.OnGame(() => room.AddServerBot())!.Value;
        ctx.OnGame(() => room.SetSlotReady(botSlot, ready: false));
        ctx.Drain();
        ctx.SendStartGame();
        outPkts = ctx.Drain();
        Assert.Equal(
            new[] { typeof(StartGameResultPacket) },
            outPkts.Select(p => p.GetType()).ToArray());
        Assert.Equal(Room.StartErrNotAllReady,
            outPkts.OfType<StartGameResultPacket>().Single().Code);

        // 3) 准备了但同队同色 -> 拒绝 (code=4)
        ctx.OnGame(() =>
        {
            room.SetSlotReady(botSlot, ready: true);
            room.SetSlotColor(botSlot, color: 0);
        });
        ctx.Drain();
        ctx.SendStartGame();
        outPkts = ctx.Drain();
        Assert.Equal(
            new[] { typeof(StartGameResultPacket) },
            outPkts.Select(p => p.GetType()).ToArray());
        Assert.Equal(Room.StartErrNeedOpponentTeam,
            outPkts.OfType<StartGameResultPacket>().Single().Code);

        // 4) 切对抗色 -> 成功开局：[111(0), 112, 100(slot0), 100(slot1), 136(带 UDP 端口), 175(飞机空投配置)]
        ctx.OnGame(() => room.SetSlotColor(botSlot, color: 3));
        ctx.Drain();
        ctx.SendStartGame(mapId: 176, themeId: 29);
        outPkts = ctx.Drain();
        Assert.Equal(
            new[]
            {
                typeof(StartGameResultPacket), typeof(GameStartMapInfoPacket), typeof(SetPlayerPacket),
                typeof(SetPlayerPacket), typeof(GameStartPacket), typeof(DynamicItemTablePacket),
            },
            outPkts.Select(p => p.GetType()).ToArray());
        Assert.Equal(0, outPkts.OfType<StartGameResultPacket>().Single().Code);
        Assert.Equal(new[] { 0, 1 },
            outPkts.OfType<SetPlayerPacket>().Select(p => p.SlotId).ToArray());

        // 核对 op 112: gameOptions = 0 (普通房), slotCount = 2, 队伍按颜色 0 / 3
        var mapInfo = outPkts.OfType<GameStartMapInfoPacket>().Single();
        Assert.Equal(0, mapInfo.GameOptions);
        Assert.Equal(2, mapInfo.SlotConfigs.Count);
        Assert.Equal(0, mapInfo.SlotConfigs[0].SlotIdx);
        Assert.Equal(0, mapInfo.SlotConfigs[0].Team);
        Assert.Equal(1, mapInfo.SlotConfigs[1].SlotIdx);
        Assert.Equal(3, mapInfo.SlotConfigs[1].Team);

        // 核对 op 136: localEndpoint 保持 NONE（规避 CA.exe sub_553AA0 对 localIp 做 htonl），timeout = 10；
        // 移植后真人槽与 Bot 槽都给服务器中继端点 (127.0.0.1, 基端口 3840 + slot)，原版真人槽为空端点、
        // Bot 槽为 portForSlot(1) = 3841——Bot 端口数值不变，真人槽改为中继是移植期有意变更。
        var gameStart = outPkts.OfType<GameStartPacket>().Single();
        Assert.Equal(UdpEndpoint.None, gameStart.LocalEndpoint);
        Assert.Equal(10, gameStart.PeerTimeoutSec);
        var peer0 = gameStart.Peers.Single(p => p.SlotId == 0);
        Assert.Equal(0x7F000001, peer0.Endpoints[0].Ip);
        Assert.Equal(3840, peer0.Endpoints[0].Port);
        var peer1 = gameStart.Peers.Single(p => p.SlotId == 1);
        Assert.Equal(0x7F000001, peer1.Endpoints[0].Ip);
        Assert.Equal(3841, peer1.Endpoints[0].Port);

        ctx.OnGame(() => room.Battle?.StopSimulation());
        ctx.FlushGameThread();
    }

    // 原测试：pluggable BotBrain drives movement, bomb placement, flame trap, rescue and enemy kill
    [Fact]
    public void PluggableBotBrainDrivesMovementBombPlacementFlameTrapRescueAndEnemyKill()
    {
        var nextIntent = new BotBattleIntent(move: BotMoveDirection.Right, placeBomb: true);
        (int, int)? lastSeenHumanPos = null;
        BotBrainRegistry.Register("test_scripted", () => new ScriptedBrain("test_scripted", obs =>
        {
            if (obs.SlotHasSeat(0))
            {
                lastSeenHumanPos = (obs.SlotPosX(0), obs.SlotPosY(0));
            }

            return nextIntent;
        }));

        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Runner Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_scripted"))!.Value;
        ctx.Drain();

        var battle = ctx.StartBattleStopped(room, mapId: 176);

        // 选一个本图真实可通行的空格（且右侧一格也通畅）作为测试起点
        var mapTpl = MapCatalog.Of(176)!;
        var startCell = mapTpl.Spawns.FirstOrDefault(c =>
                !mapTpl.IsInitiallyBlocked(c.Row, c.Col) && !mapTpl.IsInitiallyBlocked(c.Row, c.Col + 1))
            ?? Enumerable.Range(0, mapTpl.Height)
                .SelectMany(r => Enumerable.Range(0, mapTpl.Width - 1).Select(c => new MapCell(r, c)))
                .First(c => !mapTpl.IsInitiallyBlocked(c.Row, c.Col) &&
                            !mapTpl.IsInitiallyBlocked(c.Row, c.Col + 1));
        var startPx = startCell.ToBomberPixel();

        var sentMoves = new List<(int Slot, int X, int Y)>();
        var sentActions = new List<int>();
        var runner = ctx.InstallRunner(battle, mapId: 176,
            spawnPixels: new Dictionary<int, (int, int)> { [botSlot] = startPx },
            t0: 10_000L,
            sendMove: (slot, _, x, y, action, _) =>
            {
                sentMoves.Add((slot, x, y));
                sentActions.Add(action);
            });
        ctx.OnGame(() => battle.OnIntroFinished());

        // 1) 真人 UDP 移动被正确同步并传递进 BattleObservationView，且 Bot 发出合法步行动作 22 (RIGHT)
        ctx.OnGame(() => battle.OnHumanUdpMove(slotId: 0, posX: 100, posY: 120, action: 22));
        ctx.Tick(runner, nowMs: 10_030L, dtMs: 30L);
        Assert.Equal((100, 120), lastSeenHumanPos);
        Assert.Single(sentMoves);
        Assert.True(sentMoves.Single().X > startPx.X, "Bot 应向右移动");
        Assert.Equal(BotMoveDirection.Right.MoveAction, sentActions.Single());
        Assert.InRange(sentActions.Single(), 20, 23); // 步行动作必须属于 CA.exe 非骑乘范围 20..23

        // 2) Bot 意图放泡已广播 S→C op 139 且登记活跃炸弹
        var bombPkts = ctx.Drain();
        Assert.Contains(bombPkts, p => p is SetBomberEventPacket); // Bot 放泡必须广播 S→C op 139
        Assert.Equal(1, battle.ActiveBombCountForSlot(botSlot));

        // 3) 水柱命中 Bot 所在格 -> 进入受困态并广播 op 146 state=2
        nextIntent = new BotBattleIntent(move: BotMoveDirection.None, placeBomb: false);
        var botState = battle.SlotState(botSlot)!;
        ctx.OnGame(() => battle.Sim.ExplodeAt(
            centerRow: botState.GridX, centerCol: botState.GridY, power: 2, nowMs: 10_060L));
        ctx.Tick(runner, nowMs: 10_090L, dtMs: 30L);
        Assert.True(botState.IsTrapped);
        var trapPkts = ctx.Drain();
        Assert.Contains(trapPkts,
            p => p is SetBomberStatePacket s && s.SlotId == botSlot && s.State == BomberState.Trapped);

        // 4) 敌方真人靠近受困 Bot -> 触发击杀 (op 159 + op 146 state=5) 并结算人类红队胜
        ctx.OnGame(() => battle.OnHumanUdpMove(
            slotId: 0, posX: botState.PosX + 5, posY: botState.PosY, action: 22));
        ctx.Tick(runner, nowMs: 10_120L, dtMs: 30L);
        Assert.Equal(SlotMatchState.Dead, botState.MatchState);
        Assert.True(battle.GameOverSent);

        // 0ms 结算调度在游戏线程异步投递，等待 op 150 到达（原 runScheduledPendingTasks 的对应物）
        BotRoomContext.WaitUntil(
            () => ctx.OnGame(() => ctx.Session.SentPackets.Any(p => p is GameResultPacket)),
            "结算 op 150 应下发");
        var settled = ctx.Drain();
        Assert.Contains(settled, p => p is BomberDiePacket); // op 159
        Assert.Contains(settled, p => p is InitGameResultPacket); // op 169
        var result = settled.OfType<GameResultPacket>().Single(); // op 150
        Assert.Equal(0, result.WinnerTeam); // 真人红队胜
        // slot 1 (ServerBot) 经验与金币保持不变
        var botSnap = Assert.IsType<GameResultSlotSnapshot.Human>(result.Slots[1]);
        Assert.Equal(0, botSnap.ExpBefore);
        Assert.Equal(0, botSnap.ExpAfter);
        Assert.Equal(0, botSnap.LucciGained);

        // 确认真人存档赢 +1，Bot 虚拟档案绝不落盘进 PlayerRepository
        Assert.Equal(1, ctx.Players.FindByUserId(ctx.Profile.UserId)?.Win);
        var botUserId = Assert.IsType<BattleActor.ServerBot>(botState.Actor).UserId;
        Assert.Null(ctx.Players.FindByUserId(botUserId)); // 服务端 Bot 不得写入真实玩家仓储
    }

    // 原测试：teammate ServerBot keeps match alive after human dies and backToRoom auto-readies bots
    [Fact]
    public void TeammateServerBotKeepsMatchAliveAfterHumanDiesAndBackToRoomAutoReadiesBots()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("2v1 Team");
        var allyBot = ctx.OnGame(() => room.AddServerBot(color: 0))!.Value; // 与房主同色红队 (0)
        var enemyBot = ctx.OnGame(() => room.AddServerBot(color: 3))!.Value; // 敌方蓝队 (3)
        ctx.Drain();

        var battle = ctx.StartBattleStopped(room, mapId: 176);

        // 房主阵亡，但同队 allyBot 仍存活 -> 对局必须继续
        ctx.OnGame(() => battle.OnBomberDie(0));
        Assert.False(battle.GameOverSent, "同队 Bot 仍存活时不得提前结束对局");

        // 敌方 enemyBot 阵亡 -> 红队 (team 0) 胜
        ctx.OnGame(() => battle.OnBomberDie(enemyBot));
        Assert.True(battle.GameOverSent);

        // 回房后 Bot 仍在槽位且自动恢复准备态
        room.Slots[allyBot].State = 0;
        ctx.OnGame(() => room.BackToRoom(sendRoomChain: true, force: true));
        Assert.NotNull(room.Slots[allyBot].BotOccupant);
        Assert.NotNull(room.Slots[enemyBot].BotOccupant);
        Assert.Equal(SlotFlag.Ready, room.Slots[allyBot].State);
        Assert.Equal(SlotFlag.Ready, room.Slots[enemyBot].State);
        Assert.Null(room.Battle);
    }

    // 原测试：map template parses real spawns and blocked grid, and StartGameReq aligns bot to exact bin spawn
    [Fact]
    public void MapTemplateParsesRealSpawnsAndBlockedGridAndStartGameReqAlignsBotToExactBinSpawn()
    {
        foreach (var name in new[] { "Village10", "Factory04", "Cemetery04" })
        {
            Assert.True(MapCatalog.ByName.TryGetValue(name, out var tpl), $"应存在地图模板 {name}");
            Assert.Equal(tpl!.Header.MaxPlayer, tpl.Spawns.Count); // 出生点数量应等于 maxPlayer
            Assert.Contains(tpl.InitialTiles, t => !t.Walkable); // 应解析出初始不可通行格网
            foreach (var spawn in tpl.Spawns)
            {
                Assert.True(tpl.ContainsCell(spawn.Col, spawn.Row), $"{name} 出生点 {spawn} 越界");
                Assert.False(tpl.IsInitiallyBlocked(spawn.Row, spawn.Col),
                    $"{name} 出生点 {spawn} 不得被方块占据");
            }
        }

        // 在 Village10 上通过 StartGameReq 开局，验证 Bot 初始坐标与 op 112 分配的 spawnPos 严格一致
        BotBrainRegistry.Register("test_idle",
            () => new ScriptedBrain("test_idle", _ => new BotBattleIntent()));
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Village10 Spawn Check");
        room.MapId = villageRef.MapId;
        room.ThemeId = villageRef.ThemeId;
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_idle"))!.Value;
        ctx.Drain();

        ctx.SendStartGame(mapId: villageRef.MapId, themeId: villageRef.ThemeId);
        var outPkts = ctx.Drain();
        var mapInfo = outPkts.OfType<GameStartMapInfoPacket>().Single(); // op 112
        var assignedSpawn = mapInfo.SlotConfigs.Single(c => c.SlotIdx == botSlot).SpawnPos;

        var expectedCell = villageTpl.SpawnCell(assignedSpawn)!;
        var expectedPx = expectedCell.ToBomberPixel();
        var botState = room.Battle!.SlotState(botSlot)!;
        Assert.Equal(expectedPx.X, botState.PosX); // Bot 初始 posX 应等于 40*col
        Assert.Equal(expectedPx.Y, botState.PosY); // Bot 初始 posY 应等于 40*row+39
        Assert.Equal(expectedCell.Row, botState.GridX);
        Assert.Equal(expectedCell.Col, botState.GridY);

        ctx.OnGame(() => room.Battle?.StopSimulation());
        ctx.FlushGameThread();
    }

    // 原测试：bot collision blocks walking and bombing on walls until DestroyBoxReq clears the cell
    [Fact]
    public void BotCollisionBlocksWalkingAndBombingOnWallsUntilDestroyBoxReqClearsTheCell()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];

        // 找一对紧邻的 (空格, 右侧障碍格)
        var openCell = Enumerable.Range(0, villageTpl.Height)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width - 1).Select(c => new MapCell(r, c)))
            .First(c => !villageTpl.IsInitiallyBlocked(c.Row, c.Col) &&
                        villageTpl.IsInitiallyBlocked(c.Row, c.Col + 1));
        var wallRow = openCell.Row;
        var wallCol = openCell.Col + 1;

        BotBrainRegistry.Register("test_push_right", () => new ScriptedBrain("test_push_right",
            _ => new BotBattleIntent(move: BotMoveDirection.Right, placeBomb: false)));

        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Wall Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_push_right"))!.Value;
        ctx.Drain();

        var spawns = new Dictionary<int, (int, int)> { [botSlot] = openCell.ToBomberPixel() };
        var battle = ctx.StartBattleStopped(room, villageRef.MapId, spawns);
        var sentActions = new List<int>();
        var runner = ctx.InstallRunner(battle, villageRef.MapId, spawns, t0: 5_000L,
            sendMove: (_, _, _, _, action, _) => sentActions.Add(action));
        ctx.OnGame(() => battle.OnIntroFinished());

        // 1) 右侧是障碍格：Bot 推进 10 帧仍被挡在原格，不得穿透，且发出 idleAction (14)
        for (var i = 0; i < 10; i++)
        {
            ctx.Tick(runner, nowMs: 5_000L + (i + 1) * 30L, dtMs: 30L);
        }

        var state = battle.SlotState(botSlot)!;
        Assert.Equal(openCell.ToBomberPixel().X, state.PosX); // 遇墙不得穿格
        Assert.Equal(BotMoveDirection.Right.IdleAction, sentActions[^1]);

        // 2) 禁止直接在障碍格放泡
        Assert.Equal(-1, ctx.OnGame(() => battle.PlaceBotBomb(botSlot, gridRow: wallRow, gridCol: wallCol)));

        // 3) 收到客户端 C→S op 126 DestroyBoxReq (nextBoxState = 0xFFFF) 炸毁该方块后，可正常通行与放泡
        ctx.Handle(new DestroyBoxHandler(ctx.Game),
            new DestroyBoxRequest(wallRow, wallCol, SlotId: 0, DestroyBoxRequest.FullyDestroyed));
        Assert.True(battle.Sim.Board.IsWalkable(wallRow, wallCol), "op 126 消块后应清除障碍标志");

        ctx.Tick(runner, nowMs: 5_360L, dtMs: 30L);
        Assert.True(state.PosX > openCell.ToBomberPixel().X, "障碍清除后 Bot 应能向右穿行");
        Assert.Equal(BotMoveDirection.Right.MoveAction, sentActions[^1]);
        Assert.True(ctx.OnGame(() => battle.PlaceBotBomb(botSlot, gridRow: wallRow, gridCol: wallCol)) >= 0);
    }

    // 原测试：bot stays locked during intro until op172 BomberActionAckReq unlocks it
    [Fact]
    public void BotStaysLockedDuringIntroUntilOp172BomberActionAckReqUnlocksIt()
    {
        var observedElapsed = new List<long>();
        BotBrainRegistry.Register("test_intro_guard", () => new ScriptedBrain("test_intro_guard", obs =>
        {
            observedElapsed.Add(obs.ElapsedMs);
            return new BotBattleIntent(move: BotMoveDirection.Right, placeBomb: true);
        }));

        var mapTpl = MapCatalog.Of(176)!;
        var openCell = Enumerable.Range(0, mapTpl.Height)
            .SelectMany(r => Enumerable.Range(0, mapTpl.Width - 1).Select(c => new MapCell(r, c)))
            .First(c => !mapTpl.IsInitiallyBlocked(c.Row, c.Col) &&
                        !mapTpl.IsInitiallyBlocked(c.Row, c.Col + 1));
        var startPx = openCell.ToBomberPixel();

        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Intro Lock Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_intro_guard"))!.Value;
        ctx.Drain();

        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, mapId: 176, spawns);
        var sentProbes = new List<int>();
        var sentMoves = new List<(int Slot, int X, int Y)>();
        var runner = ctx.InstallRunner(battle, mapId: 176, spawns, t0: 20_000L,
            sendProbe: slot => sentProbes.Add(slot),
            sendMove: (slot, _, x, y, _, _) => sentMoves.Add((slot, x, y)));

        // 1) 出场动画期：维持 UDP Probe 保活，但绝不发 UDP Move、不调决策、不放泡
        Assert.False(runner.IsIntroUnlocked);
        ctx.Tick(runner, nowMs: 20_030L, dtMs: 30L);
        ctx.Tick(runner, nowMs: 20_900L, dtMs: 30L);
        Assert.NotEmpty(sentProbes); // 锁定期间仍应维持 UDP Probe 保活
        Assert.Empty(sentMoves); // 未解锁前不得发送 UDP Move，避免覆盖客户端 action=24 抢跑
        Assert.Empty(observedElapsed); // 未解锁前不得触发 AI 决策
        Assert.Equal(0, battle.ActiveBombCountForSlot(botSlot)); // 未解锁前不得放泡
        Assert.Equal(startPx.X, battle.SlotState(botSlot)!.PosX);

        // 2) 收到真人 UDP 包只更新坐标，不干扰开局门控（避免乱序/残留 UDP 误解锁）
        ctx.OnGame(() =>
        {
            battle.OnHumanUdpMove(slotId: 0, posX: 80, posY: 119, action: 24);
            battle.OnHumanUdpMove(slotId: 0, posX: 84, posY: 119,
                action: BotMoveDirection.Down.IdleAction);
        });
        Assert.False(runner.IsIntroUnlocked); // 未收到 C→S op 172 前不得由 UDP Move 提前解锁 Bot
        ctx.Tick(runner, nowMs: 21_200L, dtMs: 30L);
        Assert.Empty(sentMoves);
        Assert.Equal(84, battle.SlotState(0)!.PosX);

        // 3) 客户端播完 action=24 上报 C→S op 172 (BomberActionAckReq)：精确解锁且幂等
        ctx.Handle(new BomberActionAckHandler(ctx.Game), new BomberActionAckRequest(PayloadLength: 0));
        Assert.True(runner.IsIntroUnlocked, "收到 C→S op 172 后应立即解锁 Bot");
        ctx.Handle(new BomberActionAckHandler(ctx.Game), new BomberActionAckRequest(PayloadLength: 0));
        Assert.True(runner.IsIntroUnlocked);

        // 4) 解锁后首帧 tick：elapsedMs 从 0 起算，Bot 开始正常移动与放泡
        ctx.Tick(runner, nowMs: 21_230L, dtMs: 30L);
        Assert.Equal(new long[] { 0L }, observedElapsed.ToArray()); // 解锁后首帧 elapsedMs 应从 0 起算
        Assert.Single(sentMoves);
        Assert.True(sentMoves.Single().X > startPx.X);
        Assert.Equal(1, battle.ActiveBombCountForSlot(botSlot));
    }

    // 原测试：bot intro lock unlocks automatically on fallback timeout
    [Fact]
    public void BotIntroLockUnlocksAutomaticallyOnFallbackTimeout()
    {
        var mapTpl = MapCatalog.Of(176)!;
        var openCell = Enumerable.Range(0, mapTpl.Height)
            .SelectMany(r => Enumerable.Range(0, mapTpl.Width - 1).Select(c => new MapCell(r, c)))
            .First(c => !mapTpl.IsInitiallyBlocked(c.Row, c.Col) &&
                        !mapTpl.IsInitiallyBlocked(c.Row, c.Col + 1));
        var startPx = openCell.ToBomberPixel();

        BotBrainRegistry.Register("test_right_only", () => new ScriptedBrain("test_right_only",
            _ => new BotBattleIntent(move: BotMoveDirection.Right, placeBomb: false)));

        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Intro Fallback Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_right_only"))!.Value;
        ctx.Drain();
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, mapId: 176, spawns);

        var sentMoves = new List<int>();
        var runner = ctx.InstallRunner(battle, mapId: 176, spawns, t0: 30_000L,
            sendMove: (_, _, x, _, _, _) => sentMoves.Add(x),
            introFallbackTimeoutMs: 2_000L);

        ctx.Tick(runner, nowMs: 31_999L, dtMs: 30L);
        Assert.False(runner.IsIntroUnlocked);
        Assert.Empty(sentMoves);

        ctx.Tick(runner, nowMs: 32_000L, dtMs: 30L);
        Assert.True(runner.IsIntroUnlocked, "达到兜底超时后应自动解锁");
        Assert.Single(sentMoves);
        Assert.True(sentMoves.Single() > startPx.X);
    }

    // 原测试：DummyBotBrain finishes full cell without half-cell ping-pong oscillation
    [Fact]
    public void DummyBotBrainFinishesFullCellWithoutHalfCellPingPongOscillation()
    {
        var brain = new DummyBotBrain(stepPeriodMs: 1_200L, bombIntervalMs: 0L);
        const int rows = 13;
        const int cols = 15;
        // 构造一个最右侧只有 (2, 13) <-> (2, 14) 两格通畅的死胡同（复现 bot1.pcapng 的边界场景）
        var sim = new BattleSimulation(width: cols, height: rows);
        var wallTile = new InitialCellTile(TileKind.Wall);
        var initialTiles = Enumerable.Repeat(wallTile, rows * cols).ToArray();
        initialTiles[2 * cols + 13] = InitialCellTile.Empty;
        initialTiles[2 * cols + 14] = InitialCellTile.Empty;
        sim.Reset(
            initialTiles: initialTiles,
            slotSpecs: new[]
            {
                new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: 13 * 40, spawnPosY: 2 * 40 + 39),
            },
            startNowMs: 10_000L);

        var posX = 13 * 40; // 520, 对齐 (2, 13)
        var dirs = new List<BotMoveDirection>();
        var elapsed = 0L;

        // 以 33ms 步长模拟 1 秒：从 520 走到 560 之前（跨过 540 半格线时）绝不可提前掉头
        for (var i = 0; i < 30; i++)
        {
            var gridCol = SimConfig.PixelToGridCol(posX, cols);
            sim.SyncClock(10_000L + elapsed);
            sim.SetElapsedMs(elapsed);
            sim.Slots[1].PosX = posX;
            sim.Slots[1].GridCol = gridCol;
            var intent = brain.DecideBattle(sim.ObservationView(1));
            dirs.Add(intent.Move);
            posX = Math.Clamp(posX + intent.Move.Dx * 4, 520, 560);
            elapsed += 33L;
        }

        // 前 10 步从 520->560 必须一路保持 RIGHT，不得在 x=540 (gridCol=14) 处立刻折返 LEFT
        Assert.True(dirs.Take(10).All(d => d == BotMoveDirection.Right),
            $"跨半格线时必须走完一整格: {string.Join(",", dirs)}");
        // 到达 560 后转向 LEFT 并一路走完一整格回 520
        var leftStart = dirs.IndexOf(BotMoveDirection.Left);
        Assert.InRange(leftStart, 10, 12); // 到达目标格中心 560 后再折返
        Assert.True(dirs.Skip(leftStart).Take(10).All(d => d == BotMoveDirection.Left),
            $"折返后也必须走完一整格: {string.Join(",", dirs)}");
    }

    // 原测试：BotDriver reports actual nudge axis action and keeps full speed at 33ms and 200ms ticks
    // 注：原测试体只验证了 33ms 一帧的贴边滑移 action 上报，200ms 满速部分原版未落地，此处按原体对照。
    [Fact]
    public void BotDriverReportsActualNudgeAxisActionAndKeepsFullSpeedAt33msAnd200msTicks()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];
        // 找一处上方两格为 [空格, 墙]、下方两格为 [空格, 空格] 的拐角：bot 从上方偏 10px 向右挤，触发向下对齐
        var corner = Enumerable.Range(0, villageTpl.Height - 1)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width - 1).Select(c => new MapCell(r, c)))
            .First(c =>
                villageTpl.InitialTileAt(c.Row, c.Col).Walkable &&
                !villageTpl.InitialTileAt(c.Row, c.Col + 1).Walkable &&
                villageTpl.InitialTileAt(c.Row + 1, c.Col).Walkable &&
                villageTpl.InitialTileAt(c.Row + 1, c.Col + 1).Walkable);

        BotBrainRegistry.Register("test_nudge_right", () => new ScriptedBrain("test_nudge_right",
            _ => new BotBattleIntent(move: BotMoveDirection.Right)));

        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Nudge Axis Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_nudge_right"))!.Value;
        ctx.Drain();
        // 起点设在 (corner.col*40, corner.row*40 + 39 + 10)，跨在 corner.row 与 corner.row+1 之间
        var startPx = (corner.Col * 40, corner.Row * 40 + 39 + 10);
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, villageRef.MapId, spawns);

        var sentActions = new List<int>();
        var runner = ctx.InstallRunner(battle, villageRef.MapId, spawns, t0: 40_000L,
            sendMove: (_, _, _, _, action, _) => sentActions.Add(action));
        ctx.OnGame(() => battle.OnIntroFinished());

        ctx.Tick(runner, nowMs: 40_033L, dtMs: 33L);
        Assert.Equal(BotMoveDirection.Down.MoveAction, sentActions.Single()); // 向下贴边滑移时 UDP action 必须报 DOWN(23) 而非 RIGHT(22)
    }

    // 原测试：trapped ServerBot stays alive past 5s for bubble whitening and dies at 7s timeout
    [Fact]
    public void TrappedServerBotStaysAlivePast5sForBubbleWhiteningAndDiesAt7sTimeout()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Trapped Timeout Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3))!.Value;
        ctx.Drain();

        var battle = ctx.StartBattleStopped(room, mapId: 176);
        var runner = ctx.InstallRunner(battle, mapId: 176,
            spawnPixels: new Dictionary<int, (int, int)>(), t0: 10_000L);
        ctx.OnGame(() => battle.OnIntroFinished());

        var botState = battle.SlotState(botSlot)!;
        ctx.OnGame(() => battle.Sim.ExplodeAt(
            centerRow: botState.GridX, centerCol: botState.GridY, power: 2, nowMs: 10_030L));
        ctx.Tick(runner, nowMs: 10_060L, dtMs: 30L);
        Assert.True(botState.IsTrapped);
        Assert.Equal(10_060L + BotBattleRunner.TrappedTimeoutMs, botState.TrappedUntilMs);
        ctx.Drain();

        // 5s..6.9s 期间仍在泡泡中（对应客户端 m_goBubble.counter 151..200 逐渐变白阶段），不得提前处死
        ctx.Tick(runner, nowMs: 10_060L + 5_000L, dtMs: 30L);
        Assert.True(botState.IsAlive, "5s 时客户端刚进入泡泡变白阶段，服务端不得提前处死");
        Assert.True(botState.IsTrapped);

        ctx.Tick(runner, nowMs: 10_060L + BotBattleRunner.TrappedTimeoutMs - 1L, dtMs: 30L);
        Assert.True(botState.IsAlive, "7s 超时前 1ms 仍应存活");

        // 到达 7000ms 超时 -> 服务端广播 op 159 + op 146 state=5 处死 Bot
        ctx.Tick(runner, nowMs: 10_060L + BotBattleRunner.TrappedTimeoutMs, dtMs: 30L);
        Assert.Equal(SlotMatchState.Dead, botState.MatchState);
        Assert.False(botState.IsTrapped);
        var ops = ctx.Drain();
        Assert.Contains(ops, p => p is BomberDiePacket); // BomberDie(159)
        Assert.Contains(ops, p => p is BomberDeathListPacket); // BomberDeathList(146)
    }

    // 原测试：mixed human and ServerBot session chains all bombs in two phases without layer2 penetration
    [Fact]
    public void MixedHumanAndServerBotSessionChainsAllBombsInTwoPhasesWithoutLayer2Penetration()
    {
        using var ctx = new BotRoomContext(userId: 87215, charName: "Host");
        var room = ctx.CreateNormalPvpRoom("Full Two-Phase Chain Arena");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3))!.Value;
        ctx.Drain();

        var camp01Id = MapCatalog.RefByName("Camp01")!.MapId;
        // 本用例依赖对局 tick 到期引爆路径：保留真实时钟主循环，仅摘掉 Bot 自主驱动防乱跑/放泡干扰
        var battle = ctx.OnGame(() =>
        {
            var started = room.StartGame(loadedMapId: camp01Id);
            started.BotRunner = null;
            return started;
        });
        ctx.FlushGameThread();
        ctx.Drain();

        List<int> DetonatedBombIds() => ctx.Drain()
            .SelectMany(p => p switch
            {
                SetBombStatePacket s when s.State == 0 => new[] { s.BombId },
                SetBombStateBatchPacket b when b.State == 0 => b.BombIds.ToArray(),
                _ => Array.Empty<int>(),
            })
            .ToList();

        // 在 Camp01 上找一块非钉子且全可通行的 2x2 空地（避免地图箱/墙/钉子干扰）
        var baseR = -1;
        var baseC = -1;
        for (var r = 1; r < battle.BoardHeight - 2 && baseR < 0; r++)
        {
            for (var c = 1; c < battle.BoardWidth - 2; c++)
            {
                var b = battle.Sim.Board;
                if (b.IsWalkable(r, c) && !b.IsPinTileAt(r, c) &&
                    b.IsWalkable(r, c + 1) && !b.IsPinTileAt(r, c + 1) &&
                    b.IsWalkable(r + 1, c) && !b.IsPinTileAt(r + 1, c) &&
                    b.IsWalkable(r + 1, c + 1) && !b.IsPinTileAt(r + 1, c + 1))
                {
                    baseR = r;
                    baseC = c;
                    break;
                }
            }
        }

        Assert.True(baseR >= 0, "Camp01 应存在至少一处非钉子 2x2 连续可通行空地");

        // 1) onTick 到期路径：Bot 泡 201 到期引爆 -> 同帧连锁 Bot 泡 202 与相邻真人泡 101，全部广播 op 138 state=0
        var t0 = battle.Sim.NowMs;
        ctx.OnGame(() =>
        {
            battle.Sim.RegisterBomb(bombId: 201, ownerSlotId: botSlot, row: baseR, col: baseC,
                power: 1, expireAtOverrideMs: t0 + 100L);
            battle.Sim.RegisterBomb(bombId: 202, ownerSlotId: botSlot, row: baseR, col: baseC + 1,
                power: 1, expireAtOverrideMs: t0 + 2_800L);
            battle.Sim.RegisterBomb(bombId: 101, ownerSlotId: 0, row: baseR + 1, col: baseC,
                power: 1, expireAtOverrideMs: t0 + 2_800L);
        });

        BotRoomContext.WaitUntil(
            () => ctx.OnGame(() => battle.GetBomb(201) is null &&
                                   battle.GetBomb(202) is null &&
                                   battle.GetBomb(101) is null),
            "到期 Bot 泡 201 应连锁引爆 202 与真人泡 101");
        var tickDetonated = DetonatedBombIds();
        Assert.Contains(201, tickDetonated); // 到期 Bot 泡 201 必须广播 op 138 state=0
        Assert.Contains(202, tickDetonated); // 被连锁的 Bot 泡 202 必须同帧广播 op 138 state=0
        Assert.Contains(101, tickDetonated); // 被连锁的真人泡 101 必须同帧连锁并广播 op 138 state=0
        Assert.Null(battle.GetBomb(201));
        Assert.Null(battle.GetBomb(202));
        Assert.Null(battle.GetBomb(101));

        // 2) C→S op 108 路径：真人泡 101 (baseR+1, baseC) 被 op 108 引爆 ->
        //    同时连锁相邻 Bot 泡 203 (baseR+1, baseC+1)（含取消延时激活）与相邻真人泡 102 (baseR, baseC)
        ctx.OnGame(() =>
        {
            battle.Sim.RegisterBomb(bombId: 101, ownerSlotId: 0, row: baseR + 1, col: baseC,
                power: 1, expireAtOverrideMs: battle.Sim.NowMs + 2_800L);
            battle.Sim.RegisterBomb(bombId: 203, ownerSlotId: botSlot, row: baseR + 1, col: baseC + 1,
                power: 1, isSpecial: true, expireAtOverrideMs: battle.Sim.NowMs + 2_800L);
            battle.ScheduleLaunchedBombActivation(203);
            battle.Sim.RegisterBomb(bombId: 102, ownerSlotId: 0, row: baseR, col: baseC,
                power: 1, expireAtOverrideMs: battle.Sim.NowMs + 2_800L);
        });
        Assert.True(battle.LaunchedBombActivationPending(203));
        ctx.Drain();

        ctx.Handle(new BombHitHandler(ctx.Game),
            new BombHitRequest(IsWellFormed: true, TargetObjectId: 101,
                GridX: baseR + 1, GridY: baseC, DelayMs: 0, RestLength: 0));

        var op108Detonated = DetonatedBombIds();
        Assert.Equal(new[] { 101, 102, 203 }, op108Detonated.ToArray()); // op 108 引爆 101 时必须立即连锁广播真人泡 102 与 Bot 泡 203
        Assert.Null(battle.GetBomb(101));
        Assert.Null(battle.GetBomb(203));
        Assert.Null(battle.GetBomb(102));
        Assert.False(battle.LaunchedBombActivationPending(203),
            "被连锁引爆的泡必须取消待执行的落地激活排程");

        // 3) 线上防幽灵消块回归：找同一行内连续 2 格空地 + 2 格可破坏箱（空, 空, 箱1, 箱2）
        var rowClear = -1;
        var c0 = -1;
        for (var r = 0; r < battle.BoardHeight && rowClear < 0; r++)
        {
            for (var c = 0; c < battle.BoardWidth - 3; c++)
            {
                var b = battle.Sim.Board;
                if (b.IsWalkable(r, c) && !b.IsPinTileAt(r, c) &&
                    b.IsWalkable(r, c + 1) && !b.IsPinTileAt(r, c + 1) &&
                    b.IsDestructible(r, c + 2) && b.TileHpAt(r, c + 2) == 1 &&
                    b.IsDestructible(r, c + 3))
                {
                    rowClear = r;
                    c0 = c;
                    break;
                }
            }
        }

        Assert.True(rowClear >= 0, "Camp01 应存在连续 2 格非钉子空地紧邻 2 格可破坏箱子的行段");

        var t1 = battle.Sim.NowMs;
        // Bot 泡 204 在 c0 即将到期，紧邻的真人泡 103 在 c0+1 还有 2.5s 引信，两泡 power=5 均覆盖箱1(c0+2)与箱2(c0+3)
        ctx.OnGame(() =>
        {
            battle.Sim.RegisterBomb(bombId: 204, ownerSlotId: botSlot, row: rowClear, col: c0,
                power: 5, expireAtOverrideMs: t1 + 60L);
            battle.Sim.RegisterBomb(bombId: 103, ownerSlotId: 0, row: rowClear, col: c0 + 1,
                power: 5, expireAtOverrideMs: t1 + 2_500L);
        });
        ctx.Drain();

        BotRoomContext.WaitUntil(
            () => ctx.OnGame(() => battle.GetBomb(204) is null && battle.GetBomb(103) is null),
            "Bot 泡 204 到期应同帧连锁真人泡 103");
        Assert.Null(battle.GetBomb(204));
        Assert.Null(battle.GetBomb(103)); // 真人泡 103 必须同帧随 Bot 泡 204 一起引爆，不再滞留至 2.5s 后穿透二层箱
        Assert.True(battle.Sim.Board.IsWalkable(rowClear, c0 + 2),
            "第一层箱 (rowClear, c0+2) 应被炸毁");
        Assert.True(battle.Sim.Board.IsDestructible(rowClear, c0 + 3),
            "两阶段连锁下第二层箱 (rowClear, c0+3) 必须保持完好");

        // 客户端稍后补发 op 126 消除第一层箱，并推进到原 103 到期时刻，第二层箱依然完好
        // （虚拟时钟推进代替原 advanceTimeBy(2600) 真实等待，幽灵泡不存在时推进无副作用）
        ctx.OnGame(() => battle.StopSimulation());
        ctx.FlushGameThread();
        ctx.Handle(new DestroyBoxHandler(ctx.Game),
            new DestroyBoxRequest(rowClear, c0 + 2, SlotId: 0, DestroyBoxRequest.FullyDestroyed));
        ctx.OnGame(() => battle.Sim.AdvanceBombsAt(t1 + 2_600L));
        Assert.True(battle.Sim.Board.IsDestructible(rowClear, c0 + 3),
            "原真人泡到期时刻后第二层箱仍不得被幽灵引爆破坏");
    }
}
