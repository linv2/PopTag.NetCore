// 移植自 BnbEmu test/kotlin/bnbemu/bot/BotPushMovableBoxTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Headless;
using BnbEmu.Server.Game.Sim;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

public sealed class BotPushMovableBoxTest {
    private (int, int) Px(int row, int col) => ((col * 40), (row * 40 + 39));

    // 原测试：SimBoard assigns row-major movableBoxSeq matching CA LoadMap on Patrit14 and tracks slide state
    [Fact]
    public void SimBoardAssignsRowMajorMovableBoxSeqMatchingCALoadMapOnPatrit14AndTracksSlideState() {
        var patrit14 = MapCatalog.ByName["Patrit14"];
        var board = SimBoard.FromMapTemplate(patrit14);
        // Patrit14 共有 26 个可移动箱，行主序 0..25；Spawn 3 (7,4) 旁是 (7,3)#17 与 (8,4)#19，Spawn 2 (7,10) 旁是 (7,11)#18 与 (8,10)#20
        var count = 0;
        for (int r = 0, rLimit = patrit14.Height; r < rLimit; r++) {
            for (int c = 0, cLimit = patrit14.Width; c < cLimit; c++) {
                if (board.TileKindAt(r, c) == TileKind.MovableBox) {
                    Assert.Equal(count, board.MovableBoxSeqAt(r, c));
                    count++;
                } else {
                    Assert.Equal(-1, board.MovableBoxSeqAt(r, c));
                }
            }
        }
        Assert.Equal(26, count);
        Assert.Equal(17, board.MovableBoxSeqAt(7, 3));
        Assert.Equal(18, board.MovableBoxSeqAt(7, 11));
        Assert.Equal(19, board.MovableBoxSeqAt(8, 4));
        Assert.Equal(20, board.MovableBoxSeqAt(8, 10));
        // 推动 (7,3) -> (7,2)：序号 #17 随箱迁移，滑行窗内标记 sliding，到期解除
        board.OnBoxMoved(fromRow: 7, fromCol: 3, toRow: 7, toCol: 2, slideUntilMs: 1_300L);
        Assert.Equal(TileKind.Empty, board.TileKindAt(7, 3));
        Assert.Equal(-1, board.MovableBoxSeqAt(7, 3));
        Assert.Equal(TileKind.MovableBox, board.TileKindAt(7, 2));
        Assert.Equal(17, board.MovableBoxSeqAt(7, 2));
        Assert.True(board.IsMovableBoxSliding(7, 2, nowMs: 1_299L));
        Assert.Equal(1, board.BoxSlideRemainingMsAt(7, 2, nowMs: 1_299L));
        Assert.False(board.IsMovableBoxSliding(7, 2, nowMs: 1_300L));
        Assert.Equal(0, board.BoxSlideRemainingMsAt(7, 2, nowMs: 1_300L));
        // 炸毁可移动箱时清空 boxSeq 与滑行态
        board.OnBoxDestroyed(7, 2);
        Assert.Equal(-1, board.MovableBoxSeqAt(7, 2));
        Assert.False(board.IsMovableBoxSliding(7, 2, nowMs: 1_000L));
    }

    // 原测试：BattleSimulation push physics enforces hold time, slide lock, blockers, item crush, UFO pass-through and lane alignment
    [Fact]
    public void BattleSimulationPushPhysicsEnforcesHoldTimeSlideLockBlockersItemCrushUFOPassThroughAndLaneAlignment() {
        var grid = Enumerable.Range(0, 5 * 7).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        it[2 * 7 + 2] = new InitialCellTile(TileKind.MovableBox, 1); // seq=0
        it[1 * 7 + 2] = new InitialCellTile(TileKind.Wall);
            });
        var sim = new BattleSimulation(width: 7, height: 5, config: new SimConfig(boxPushHoldMs: 180L, boxSlideMs: 300L));
        // 起点偏离行中心 6px，验证自动对齐垂直轴后再蓄力推箱
        var (sx, sy) = Px(2, 1);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sx, spawnPosY: sy - 6) },
                    startNowMs: 0L
                );
        // 目标格放一颗普通道具：应可推入且压毁该道具
        sim.Board.AddGroundItem(itemSeq: 50, row: 2, col: 3, itemType: 1, nowMs: 0L);
        // 局部类型 PushEvt 已提升为嵌套类（见类尾）
        var events = new List<PushEvt>();
        var sink = new TestBattleEventSink { OnBoxPushed = (slotId, boxSeq, fromRow, fromCol, toRow, toCol) => {
        events.Add(new PushEvt(slotId, boxSeq, fromRow, fromCol, toRow, toCol));
        } };
        // 先对齐 6px（2 帧）+ 蓄力 180ms（6 帧）= 8 帧左右触发推箱
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 4; repeatIndex++) {
            sim.Step(30L, sink);
        }
        Assert.True(events.Count == 0, "未满 180ms 蓄力前不应提前推箱");
        Assert.Equal(BotMoveDirection.Right.MoveAction, sim.Slots[0].Action);
        for (var repeatIndex = 0; repeatIndex < 6; repeatIndex++) {
            sim.Step(30L, sink);
        }
        Assert.Single(events);
        Assert.Equal(new PushEvt(0, 0, 2, 2, 2, 3), events[0]);
        Assert.Equal(TileKind.Empty, sim.Board.TileKindAt(2, 2));
        Assert.Equal(TileKind.MovableBox, sim.Board.TileKindAt(2, 3));
        Assert.Equal(-1, sim.Board.ItemSeqAt(2, 3));
        // 300ms 滑行动画期内不得再次推动该箱
        Assert.False(sim.CanPushMovableBox(0, 2, 3, BotMoveDirection.Right), "滑行期内不可二次推箱");
        // 推箱后角色走进 (2,2)，等滑行结束；此时在 (2,4) 放障碍/水泡/不可覆盖道具/角色均应阻止推动
        sim.SyncClock(sim.NowMs + 400L);
        Assert.True(sim.CanPushMovableBox(0, 2, 3, BotMoveDirection.Right));
        sim.Board.SetObstacle(2, 4, 3);
        Assert.False(sim.CanPushMovableBox(0, 2, 3, BotMoveDirection.Right), "目标格有地面陷阱时不可推箱");
        sim.Board.RemoveObstacle(2, 4);
        sim.Board.AddGroundItem(itemSeq: 51, row: 2, col: 4, itemType: SimBoard.UnoverridableItemType, nowMs: sim.NowMs);
        Assert.False(sim.CanPushMovableBox(0, 2, 3, BotMoveDirection.Right), "目标格有 139 不可覆盖道具时不可推箱");
        sim.Board.RemoveGroundItemAt(2, 4);
        sim.RegisterBomb(bombId: 100, ownerSlotId: 0, row: 2, col: 4, power: 1, fuseMs: 2_000L);
        Assert.False(sim.CanPushMovableBox(0, 2, 3, BotMoveDirection.Right), "目标格有活跃水泡时不可推箱");
        sim.ClearBombs();
        // 目标格有存活角色占位时不可推箱（CA.exe sub_55E32C）
        var simWithBlocker = new BattleSimulation(width: 7, height: 5);
        simWithBlocker.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(2, 3).Item1, spawnPosY: Px(2, 3).Item2) }
                );
        Assert.False(simWithBlocker.CanPushMovableBox(0, 2, 2, BotMoveDirection.Right), "目标格有存活角色占位时不可推箱");
        // 飞艇载具（canPassBox = true）应直接飞过箱顶而非推箱
        var ufoItem = BattleAttrCatalog.ItemSpecs.First(spec => BattleAttrCatalog.ShipSpecForItem(spec.ItemType)?.CanPassBox == true).ItemType;
        simWithBlocker.ApplyItemToSlot(0, ufoItem);
        Assert.False(simWithBlocker.CanPushMovableBox(0, 2, 2, BotMoveDirection.Right), "穿箱载具不应推箱");
    }

    // 原测试：Basic and Tactical break out of all 8 Patrit14 spawns including 1x1 movable-box traps and high-power corridors
    [Fact]
    public void BasicAndTacticalBreakOutOfAll8Patrit14SpawnsIncluding1x1MovableBoxTrapsAndHighPowerCorridors() {
        var patrit14 = MapCatalog.ByName["Patrit14"];
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        // 覆盖全部 8 个出生点；另额外测试 Spawn 0/1 在 2 威力、Spawn 4/5 在 3 威力下直廊无法直接放泡必须推箱破局
        // 局部类型 Case 已提升为嵌套类（见类尾）
        var cases = new[] { new Case(spawnIdx: 0, enemyIdx: 1, extraPower: 0, mustPush: false), new Case(spawnIdx: 0, enemyIdx: 1, extraPower: 1, mustPush: true), new Case(spawnIdx: 1, enemyIdx: 0, extraPower: 1, mustPush: true), new Case(spawnIdx: 2, enemyIdx: 3, extraPower: 0, mustPush: true), new Case(spawnIdx: 3, enemyIdx: 2, extraPower: 0, mustPush: true), new Case(spawnIdx: 4, enemyIdx: 5, extraPower: 2, mustPush: true), new Case(spawnIdx: 5, enemyIdx: 4, extraPower: 2, mustPush: true), new Case(spawnIdx: 6, enemyIdx: 7, extraPower: 0, mustPush: false), new Case(spawnIdx: 7, enemyIdx: 6, extraPower: 0, mustPush: false) }; // 1x3 直廊 + 2 威力必推箱 // 1x3 直廊镜像 + 2 威力必推箱 // (7,10) 1x1 纯推箱锁闭点 // (7,4)  1x1 纯推箱锁闭点 // 1x4 直廊 + 3 威力必推箱 // 1x4 直廊镜像 + 3 威力必推箱
        foreach (var (name, factory) in brains) {
            foreach (var c in cases) {
                var sp = patrit14.Spawns[c.SpawnIdx];
                var esp = patrit14.Spawns[c.EnemyIdx];
                var sim = new BattleSimulation(width: patrit14.Width, height: patrit14.Height, config: new SimConfig(matchTimeoutMs: 30_000L));
                sim.Reset(
                                    initialTiles: patrit14.CopyInitialTileGrid(),
                                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sp.ToBomberPixel().Item1, spawnPosY: sp.ToBomberPixel().Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: esp.ToBomberPixel().Item1, spawnPosY: esp.ToBomberPixel().Item2) }
                                );
                sim.Slots[0].Stats.BombPower = Math.Min((sim.Slots[0].Stats.BombPower + c.ExtraPower), sim.Slots[0].Stats.MaxBombPower);
                var brain = factory().Also(it => it.Reset());
                var metrics = new SimMetricsSink();
                var visitedCells = new HashSet<int>();
                for (var repeatIndex = 0; repeatIndex < 450; repeatIndex++) {
                    // 约 13.5 秒
                    var slot = sim.Slots[0];
                    if (!slot.IsAlive || slot.IsTrapped) continue;
                    visitedCells.Add(slot.GridRow * patrit14.Width + slot.GridCol);
                    sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                    sim.Step(30L, metrics);
                }
                var label = $"{name}@Patrit14 spawn={c.SpawnIdx}({sp.Row},{sp.Col}) power={sim.Slots[0].Stats.BombPower}";
                Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{label} 破局过程不得自杀/受困");
                if (c.MustPush) {
                    Assert.True(metrics.BoxesPushed[0] >= 1, $"{label} 必须主动推开可移动箱子 (boxesPushed={metrics.BoxesPushed[0]})");
                }
                Assert.True(visitedCells.Count >= 4, $"{label} 必须走出出生封锁区 (visited={visitedCells.Count})");
                Assert.True(metrics.BoxesDestroyed[0] >= 1, $"{label} 推箱开出安全空间后应继续炸箱发育 (destroyed={metrics.BoxesDestroyed[0]})");
            }
        }
    }

    // 原测试：Basic and Tactical perform chained multi-push breakout in narrow tunnel
    [Fact]
    public void BasicAndTacticalPerformChainedMultiPushBreakoutInNarrowTunnel() {
        // 窄道二次推箱破局：
        // row 1: # 0 M . . #
        // row 2: # # # . # #
        // 必须先把 M 从 (1,2) 推到 (1,3)，走进 (1,2)，再把 M 从 (1,3) 推到 (1,4)，才能拐进 (2,3) 形成安全 L 型空间
        var grid = Enumerable.Range(0, 5 * 6).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        it[1 * 6 + 1] = InitialCellTile.Empty;
        it[1 * 6 + 2] = new InitialCellTile(TileKind.MovableBox, 1);
        it[1 * 6 + 3] = InitialCellTile.Empty;
        it[1 * 6 + 4] = InitialCellTile.Empty;
        it[2 * 6 + 3] = InitialCellTile.Empty;
        it[3 * 6 + 3] = new InitialCellTile(TileKind.Box, 1);
        it[4 * 6 + 3] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 6, height: 5, config: new SimConfig(matchTimeoutMs: 30_000L));
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(1, 1).Item1, spawnPosY: Px(1, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(4, 3).Item1, spawnPosY: Px(4, 3).Item2) }
                        );
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            var reachedTurn = false;
            for (var repeatIndex = 0; repeatIndex < 240; repeatIndex++) {
                if (sim.Slots[0].GridRow == 2 && sim.Slots[0].GridCol == 3) reachedTurn = true;
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{name} 连续推箱不得死亡");
            Assert.True(metrics.BoxesPushed[0] >= 2, $"{name} 必须完成至少 2 次连续推箱 (actual={metrics.BoxesPushed[0]})");
            Assert.True(reachedTurn || sim.Board.IsWalkable(3, 3), $"{name} 应经连续推箱成功抵达拐角并开路");
        }
    }

    // 原测试：Basic and Tactical push adjacent movable box to escape lethal bomb trap
    [Fact]
    public void BasicAndTacticalPushAdjacentMovableBoxToEscapeLethalBombTrap() {
        // 绝境推箱逃生：Bot 在 (2,2)，左侧 (2,1) 有一颗 1.4s 威力 3 水泡，上下为墙，右侧 (2,3) 为可推箱且 (2,4) 为空地；
        // 唯一活路是向右顶开 (2,3)->(2,4) 并钻进 (2,3) 后继续向下拐到 (3,3) 避开水柱
        var grid = Enumerable.Range(0, 5 * 6).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        it[2 * 6 + 1] = InitialCellTile.Empty;
        it[2 * 6 + 2] = InitialCellTile.Empty;
        it[2 * 6 + 3] = new InitialCellTile(TileKind.MovableBox, 1);
        it[2 * 6 + 4] = InitialCellTile.Empty;
        it[3 * 6 + 3] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 6, height: 5);
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 2).Item1, spawnPosY: Px(2, 2).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2) }
                        );
            sim.RegisterBomb(bombId: 1, ownerSlotId: 1, row: 2, col: 1, power: 3, fuseMs: 1_400L);
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            for (var repeatIndex = 0; repeatIndex < 90; repeatIndex++) {
                // 2.7s，覆盖引爆+火焰窗
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.True(metrics.BoxesPushed[0] >= 1, $"{name} 绝境下必须触发推箱逃生");
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{name} 推箱逃生后必须存活");
        }
    }

    // 原测试：Basic and Tactical break out of all 1x1 movable-box locked spawns across standard 15x13 maps
    [Fact]
    public void BasicAndTacticalBreakOutOfAll1x1MovableBoxLockedSpawnsAcrossStandard15x13Maps() {
        var dr = new[] { 0, -1, 0, 1 };
        var dc = new[] { -1, 0, 1, 0 };
        // 局部类型 LockedSpawn 已提升为嵌套类（见类尾）
        var lockedSpawns = new List<LockedSpawn>();
        foreach (var tpl in MapCatalog.All) {
            if (tpl.Width != 15 || tpl.Height != 13 || tpl.MonsterStage != null || tpl.Spawns.Count < 2) continue;
            for (int si = 0, siLimit = tpl.Spawns.Count; si < siLimit; si++) {
                var sp = tpl.Spawns[si];
                var enemyIdx2 = (si + 1) % tpl.Spawns.Count;
                if (sp == tpl.Spawns[enemyIdx2]) continue;
                var openAdj = 0;
                var pushableAdj = 0;
                for (int d = 0, dLimit = 4; d < dLimit; d++) {
                    var nr = sp.Row + dr[d];
                    var nc = sp.Col + dc[d];
                    if (!tpl.ContainsCell(nc, nr)) continue;
                    var tile = tpl.InitialTileAt(nr, nc);
                    if (tile.Walkable) openAdj++;
                    if (tile.Kind == TileKind.MovableBox) {
                        var tr = nr + dr[d];
                        var tc = nc + dc[d];
                        if (tpl.ContainsCell(tc, tr) && tpl.InitialTileAt(tr, tc).Walkable) {
                            pushableAdj++;
                        }
                    }
                }
                if (openAdj == 0 && pushableAdj > 0) {
                    lockedSpawns.Add(new LockedSpawn(tpl.Name, si, enemyIdx2));
                }
            }
        }
        Assert.True(lockedSpawns.Count > 0, "应至少扫描到包括 Patrit14 在内的纯推箱锁闭出生点");
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var failures = new List<string>();
            foreach (var ls in lockedSpawns) {
                var tpl = MapCatalog.ByName[ls.MapName];
                var sp = tpl.Spawns[ls.SpawnIdx];
                var esp = tpl.Spawns[ls.EnemyIdx];
                var sim = new BattleSimulation(width: tpl.Width, height: tpl.Height, config: new SimConfig(matchTimeoutMs: 20_000L));
                sim.Reset(
                                    initialTiles: tpl.CopyInitialTileGrid(),
                                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sp.ToBomberPixel().Item1, spawnPosY: sp.ToBomberPixel().Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: esp.ToBomberPixel().Item1, spawnPosY: esp.ToBomberPixel().Item2) }
                                );
                var brain = factory().Also(it => it.Reset());
                var metrics = new SimMetricsSink();
                var leftSpawn = false;
                for (var repeatIndex = 0; repeatIndex < 200; repeatIndex++) {
                    // 6 秒内必须推开箱子并走出锁闭格
                    var slot = sim.Slots[0];
                    if (!slot.IsAlive || slot.IsTrapped) continue;
                    if (slot.GridRow != sp.Row || slot.GridCol != sp.Col) leftSpawn = true;
                    sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                    sim.Step(30L, metrics);
                }
                if (metrics.BoxesPushed[0] < 1 || !leftSpawn || !sim.Slots[0].IsAlive || sim.Slots[0].IsTrapped) {
                    failures.Add($"{ls.MapName}#{ls.SpawnIdx}({sp.Row},{sp.Col}): pushed={metrics.BoxesPushed[0]} left={leftSpawn} alive={sim.Slots[0].IsAlive} trapped={sim.Slots[0].IsTrapped}");
                }
            }
            Assert.True(failures.Count == 0, $"{name} 在全部 {lockedSpawns.Count} 个纯推箱锁闭出生点必须全部成功破局，失败项: {failures}");
        }
    }

    // 原测试：Patrit14 4-bot headless match actively pushes movable boxes without spawn deadlock
    [Fact]
    public void Patrit144BotHeadlessMatchActivelyPushesMovableBoxesWithoutSpawnDeadlock() {
        var spec = HeadlessMatchSpec.ForMapName(
                    mapName: "Patrit14",
                    slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: () => new TacticalBotBrain()), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: () => new TacticalBotBrain()), new HeadlessSlotConfig(slotId: 2, teamId: 0, brainFactory: () => new BasicBotBrain()), new HeadlessSlotConfig(slotId: 3, teamId: 1, brainFactory: () => new BasicBotBrain()) },
                    seed: 42,
                    config: new SimConfig(matchTimeoutMs: 60_000L),
                    maxTicks: 1_500
                );
        var res = HeadlessMatchRunner.RunMatch(spec);
        // slot 2 (spawn 2 = (7,10)) 与 slot 3 (spawn 3 = (7,4)) 均为 1x1 锁闭出生点，必须推箱并活动
        var m2 = res.SlotMetrics[2];
        var m3 = res.SlotMetrics[3];
        Assert.True(m2.BoxesPushed >= 1, $"Patrit14 spawn 2 Bot 必须推箱破局 (metrics={m2})");
        Assert.True(m3.BoxesPushed >= 1, $"Patrit14 spawn 3 Bot 必须推箱破局 (metrics={m3})");
        Assert.True(m2.StepsMoved >= 20 && m3.StepsMoved >= 20, "Patrit14 锁闭出生点 Bot 破局后应持续活跃移动");
        Assert.True(m2.BoxesDestroyed + m3.BoxesDestroyed >= 2, "Patrit14 锁闭出生点 Bot 破局后应正常炸箱发育");
    }

    // 原测试：Basic and Tactical align to lane center before perpendicular push without corner-assist oscillation
    [Fact]
    public void BasicAndTacticalAlignToLaneCenterBeforePerpendicularPushWithoutCornerAssistOscillation() {
        // 复现跨格推箱高频抽搐现场：
        // row 1: # . . # # #
        // row 2: # 0 M . # #
        // row 3: # # A # # #  (受困队友 A 在 (3,2)，推开 (2,2)->(2,3) 即可直通营救)
        // 角色位于 (2,1) 但 posY 偏上 20px（跨 (1,1)/(2,1)），且 (1,2) 为空地；
        // 若不先对齐到 (2,1) 中心就直接向右推 (2,2)，拐角辅助会把角色滑回 (1,1) 形成无限抽搐。
        var grid = Enumerable.Range(0, 5 * 6).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        it[1 * 6 + 1] = InitialCellTile.Empty;
        it[1 * 6 + 2] = InitialCellTile.Empty;
        it[2 * 6 + 1] = InitialCellTile.Empty;
        it[2 * 6 + 2] = new InitialCellTile(TileKind.MovableBox, 1);
        it[2 * 6 + 3] = InitialCellTile.Empty;
        it[3 * 6 + 2] = InitialCellTile.Empty;
        it[4 * 6 + 4] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 6, height: 5, config: new SimConfig(trappedTimeoutMs: 10_000L));
            var (sx, sy) = Px(2, 1);
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sx, spawnPosY: sy - 20), new SimSlotSpec(slotId: 1, teamId: 0, isSimulated: false, spawnPosX: Px(3, 2).Item1, spawnPosY: Px(3, 2).Item2), new SimSlotSpec(slotId: 2, teamId: 1, isSimulated: false, spawnPosX: Px(4, 4).Item1, spawnPosY: Px(4, 4).Item2) }
                        );
            // 禁止放泡确保走推箱破壁救队友路径
            sim.Slots[0].Stats.BombCapacity = 0;
            Assert.True(sim.TrapActor(1));
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            var rowFlips = 0;
            var prevRow = sim.Slots[0].GridRow;
            for (var repeatIndex = 0; repeatIndex < 60; repeatIndex++) {
                // 1.8 秒内必须顺利对齐并推开箱子救出队友
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
                var r = sim.Slots[0].GridRow;
                if (r != prevRow) {
                    rowFlips++;
                    prevRow = r;
                }
            }
            Assert.True(metrics.BoxesPushed[0] >= 1, $"{name} 跨格位置应先归位再成功推箱 (pushed={metrics.BoxesPushed[0]})");
            Assert.False(sim.Slots[1].IsTrapped, $"{name} 推箱破壁后应成功营救受困队友");
            Assert.True(rowFlips <= 3, $"{name} 不应发生跨格高频抽搐 (rowFlips={rowFlips})");
        }
    }

    // 原测试：Basic and Tactical do not hijack open combat or active bomb breakout to push side movable boxes
    [Fact]
    public void BasicAndTacticalDoNotHijackOpenCombatOrActiveBombBreakoutToPushSideMovableBoxes() {
        // 1) 开阔交战期：通敌路径畅通，侧边有可推箱遮挡一颗道具，不得抢夺战斗走位去推箱
        var openGrid = Enumerable.Range(0, 5 * 7).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        for (int c = 1, cLimit = 5; c <= cLimit; c++) it[2 * 7 + c] = InitialCellTile.Empty;
        it[1 * 7 + 2] = new InitialCellTile(TileKind.MovableBox, 1);
        it[0 * 7 + 2] = InitialCellTile.Empty;
        it[1 * 7 + 3] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim2 = new BattleSimulation(width: 7, height: 5);
            sim2.Reset(
                            initialTiles: openGrid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 2).Item1, spawnPosY: Px(2, 2).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(2, 5).Item1, spawnPosY: Px(2, 5).Item2) }
                        );
            sim2.Board.AddGroundItem(itemSeq: 99, row: 0, col: 2, itemType: 1, nowMs: 0L);
            var brain2 = factory().Also(it => it.Reset());
            var metrics2 = new SimMetricsSink();
            for (var repeatIndex = 0; repeatIndex < 30; repeatIndex++) {
                sim2.SetIntent(0, brain2.DecideBattle(sim2.ObservationView(0)));
                sim2.Step(30L, metrics2);
            }
            Assert.Equal(0, metrics2.BoxesPushed[0]);
        }
        // 2) 正常开荒放泡期（Patrit14 Spawn 0）：已放下开局泡炸 (0,7) 时，不得误判锁闭去推 (1,4)->(2,4)
        var patrit14 = MapCatalog.ByName["Patrit14"];
        var sp0 = patrit14.Spawns[0];
        var sp1 = patrit14.Spawns[1];
        var sim = new BattleSimulation(width: patrit14.Width, height: patrit14.Height);
        sim.Reset(
                    initialTiles: patrit14.CopyInitialTileGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sp0.ToBomberPixel().Item1, spawnPosY: sp0.ToBomberPixel().Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: sp1.ToBomberPixel().Item1, spawnPosY: sp1.ToBomberPixel().Item2) }
                );
        var brain = new TacticalBotBrain().Also(it => it.Reset());
        var metrics = new SimMetricsSink();
        for (var repeatIndex = 0; repeatIndex < 80; repeatIndex++) {
            // 前 2.4 秒：开局放泡等待引爆期
            sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
            sim.Step(30L, metrics);
        }
        Assert.Equal(0, metrics.BoxesPushed[0]);
        Assert.True(metrics.BombsPlaced[0] >= 1, "Patrit14 Spawn 0 应正常放泡破箱开路");
    }

    private sealed class PushEvt {
        public int Slot { get; }

        public int Seq { get; }

        public int Fr { get; }

        public int Fc { get; }

        public int Tr { get; }

        public int Tc { get; }

        public PushEvt(int slot, int seq, int fr, int fc, int tr, int tc) {
            Slot = slot;
            Seq = seq;
            Fr = fr;
            Fc = fc;
            Tr = tr;
            Tc = tc;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public PushEvt Copy(int? slot = null, int? seq = null, int? fr = null, int? fc = null, int? tr = null, int? tc = null) => new PushEvt(slot: slot ?? Slot, seq: seq ?? Seq, fr: fr ?? Fr, fc: fc ?? Fc, tr: tr ?? Tr, tc: tc ?? Tc);

        public override bool Equals(object? obj) => obj is PushEvt other && EqualityComparer<int>.Default.Equals(Slot, other.Slot) && EqualityComparer<int>.Default.Equals(Seq, other.Seq) && EqualityComparer<int>.Default.Equals(Fr, other.Fr) && EqualityComparer<int>.Default.Equals(Fc, other.Fc) && EqualityComparer<int>.Default.Equals(Tr, other.Tr) && EqualityComparer<int>.Default.Equals(Tc, other.Tc);

        public override int GetHashCode() => HashCode.Combine(Slot, Seq, Fr, Fc, Tr, Tc);

        public override string ToString() => $"PushEvt(slot={Slot}, seq={Seq}, fr={Fr}, fc={Fc}, tr={Tr}, tc={Tc})";
    }

    private sealed class Case {
        public int SpawnIdx { get; }

        public int EnemyIdx { get; }

        public int ExtraPower { get; }

        public bool MustPush { get; }

        public Case(int spawnIdx, int enemyIdx, int extraPower, bool mustPush) {
            SpawnIdx = spawnIdx;
            EnemyIdx = enemyIdx;
            ExtraPower = extraPower;
            MustPush = mustPush;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public Case Copy(int? spawnIdx = null, int? enemyIdx = null, int? extraPower = null, bool? mustPush = null) => new Case(spawnIdx: spawnIdx ?? SpawnIdx, enemyIdx: enemyIdx ?? EnemyIdx, extraPower: extraPower ?? ExtraPower, mustPush: mustPush ?? MustPush);

        public override bool Equals(object? obj) => obj is Case other && EqualityComparer<int>.Default.Equals(SpawnIdx, other.SpawnIdx) && EqualityComparer<int>.Default.Equals(EnemyIdx, other.EnemyIdx) && EqualityComparer<int>.Default.Equals(ExtraPower, other.ExtraPower) && EqualityComparer<bool>.Default.Equals(MustPush, other.MustPush);

        public override int GetHashCode() => HashCode.Combine(SpawnIdx, EnemyIdx, ExtraPower, MustPush);

        public override string ToString() => $"Case(spawnIdx={SpawnIdx}, enemyIdx={EnemyIdx}, extraPower={ExtraPower}, mustPush={MustPush})";
    }

    private sealed class LockedSpawn {
        public string MapName { get; }

        public int SpawnIdx { get; }

        public int EnemyIdx { get; }

        public LockedSpawn(string mapName, int spawnIdx, int enemyIdx) {
            MapName = mapName;
            SpawnIdx = spawnIdx;
            EnemyIdx = enemyIdx;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public LockedSpawn Copy(string? mapName = null, int? spawnIdx = null, int? enemyIdx = null) => new LockedSpawn(mapName: mapName ?? MapName, spawnIdx: spawnIdx ?? SpawnIdx, enemyIdx: enemyIdx ?? EnemyIdx);

        public override bool Equals(object? obj) => obj is LockedSpawn other && EqualityComparer<string>.Default.Equals(MapName, other.MapName) && EqualityComparer<int>.Default.Equals(SpawnIdx, other.SpawnIdx) && EqualityComparer<int>.Default.Equals(EnemyIdx, other.EnemyIdx);

        public override int GetHashCode() => HashCode.Combine(MapName, SpawnIdx, EnemyIdx);

        public override string ToString() => $"LockedSpawn(mapName={MapName}, spawnIdx={SpawnIdx}, enemyIdx={EnemyIdx})";
    }
}

// 测试用委托型 BattleEventSink（对应原版匿名 object : BattleEventSink，捕获局部变量走 lambda 闭包）。
file sealed class TestBattleEventSink : BattleEventSink {
    public Action<int, int, int, int>? OnActorMoved { get; set; }
    public Action<int, int, int, int, int>? OnBombPlaced { get; set; }
    public Action<int, int, int>? OnBombStateChanged { get; set; }
    public Action<int, int, int, int, int>? OnBombExploded { get; set; }
    public Action<int, int, int, int, int>? OnBoxDestroyed { get; set; }
    public Action<int, int, int, int, int, int>? OnBoxPushed { get; set; }
    public Action<int, int, int, int, int>? OnItemPicked { get; set; }
    public Action<int, int, int>? OnObstacleConsumed { get; set; }
    public Action<int, int, int, int>? OnActorTrapped { get; set; }
    public Action<int, int, int>? OnActorDismounted { get; set; }
    public Action<int, int, int, int>? OnActorRescued { get; set; }
    public Action<int, int, int>? OnActorUsedNeedle { get; set; }
    public Action<int, int, int, int, int, int, int>? OnActorSpringJumped { get; set; }
    public Action<int, long>? OnActorShieldActivated { get; set; }
    public Action<int, long>? OnActorShieldBroken { get; set; }
    public Action<int, int, int, int, int, int, int>? OnActorThrewDart { get; set; }
    public Action<int, int, int, int, int>? OnItemDropped { get; set; }
    public Action<int, int>? OnActorDied { get; set; }
    public Action<SimMatchOutcome, int>? OnMatchOutcomePending { get; set; }
    public Action<SimMatchOutcome>? OnMatchFinished { get; set; }

    void BattleEventSink.OnActorMoved(int slotId, int posX, int posY, int action) => OnActorMoved?.Invoke(slotId, posX, posY, action);
    void BattleEventSink.OnBombPlaced(int slotId, int bombId, int row, int col, int power) => OnBombPlaced?.Invoke(slotId, bombId, row, col, power);
    void BattleEventSink.OnBombStateChanged(int bombId, int ownerSlotId, int newState) => OnBombStateChanged?.Invoke(bombId, ownerSlotId, newState);
    void BattleEventSink.OnBombExploded(int bombId, int ownerSlotId, int row, int col, int power) => OnBombExploded?.Invoke(bombId, ownerSlotId, row, col, power);
    void BattleEventSink.OnBoxDestroyed(int row, int col, int revealedItemSeq, int revealedItemType, int ownerSlotId) => OnBoxDestroyed?.Invoke(row, col, revealedItemSeq, revealedItemType, ownerSlotId);
    void BattleEventSink.OnBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol) => OnBoxPushed?.Invoke(slotId, boxSeq, fromRow, fromCol, toRow, toCol);
    void BattleEventSink.OnItemPicked(int slotId, int row, int col, int itemSeq, int itemType) => OnItemPicked?.Invoke(slotId, row, col, itemSeq, itemType);
    void BattleEventSink.OnObstacleConsumed(int slotId, int row, int col) => OnObstacleConsumed?.Invoke(slotId, row, col);
    void BattleEventSink.OnActorTrapped(int slotId, int posX, int posY, int attackerSlotId) => OnActorTrapped?.Invoke(slotId, posX, posY, attackerSlotId);
    void BattleEventSink.OnActorDismounted(int slotId, int posX, int posY) => OnActorDismounted?.Invoke(slotId, posX, posY);
    void BattleEventSink.OnActorRescued(int slotId, int saverSlotId, int posX, int posY) => OnActorRescued?.Invoke(slotId, saverSlotId, posX, posY);
    void BattleEventSink.OnActorUsedNeedle(int slotId, int posX, int posY) => OnActorUsedNeedle?.Invoke(slotId, posX, posY);
    void BattleEventSink.OnActorSpringJumped(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dirIndex) => OnActorSpringJumped?.Invoke(slotId, fromX, fromY, dstRow, dstCol, jumpCount, dirIndex);
    void BattleEventSink.OnActorShieldActivated(int slotId, long durationMs) => OnActorShieldActivated?.Invoke(slotId, durationMs);
    void BattleEventSink.OnActorShieldBroken(int slotId, long remainingMs) => OnActorShieldBroken?.Invoke(slotId, remainingMs);
    void BattleEventSink.OnActorThrewDart(int slotId, int startX, int startY, int dirIndex, int rangePx, int targetBombId, int delayMs) => OnActorThrewDart?.Invoke(slotId, startX, startY, dirIndex, rangePx, targetBombId, delayMs);
    void BattleEventSink.OnItemDropped(int slotId, int itemSeq, int itemType, int row, int col) => OnItemDropped?.Invoke(slotId, itemSeq, itemType, row, col);
    void BattleEventSink.OnActorDied(int slotId, int killerSlotId) => OnActorDied?.Invoke(slotId, killerSlotId);
    void BattleEventSink.OnMatchOutcomePending(SimMatchOutcome outcome, int winnerSlotId) => OnMatchOutcomePending?.Invoke(outcome, winnerSlotId);
    void BattleEventSink.OnMatchFinished(SimMatchOutcome outcome) => OnMatchFinished?.Invoke(outcome);
}
