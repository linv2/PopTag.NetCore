// 移植自 BnbEmu test/kotlin/bnbemu/sim/BattleSimulationTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BattleConfig = BnbEmu.Server.Configuration.BattleConfig;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Headless;
using BnbEmu.Server.Game.Sim;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

//
// 纯无头确定性仿真内核 [bnbemu.server.sim.BattleSimulation] 单元测试：
// 零 Netty、零 `EmbeddedChannel`、零 `Room`、零 `OpcodeManager`、零 `Thread.sleep`。
//
public sealed class BattleSimulationTest {
    private InitialCellTile[] OpenGrid(int w = 7, int h = 7, Action<InitialCellTile[]>? setup = null) {
        var setupResolved = setup ?? ((p0) => {

        });
        return Enumerable.Range(0, w * h).Select(it => InitialCellTile.Empty).ToArray().Also(setupResolved);
    }

    private (int, int) Px(int row, int col) => ((col * 40), (row * 40 + 39));

    // 原测试：virtual clock bomb fuse and BFS chain detonation trigger instantaneously without wall clock
    [Fact]
    public void VirtualClockBombFuseAndBFSChainDetonationTriggerInstantaneouslyWithoutWallClock() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(bombFuseMs: 2_800L, gameOverDelayMs: 0L));
        var (p0x, p0y) = Px(0, 0);
        var (p1x, p1y) = Px(3, 5); // 站在泡 B 的右翼射程内（泡 A 够不到 (3,5)，只能靠连锁引爆泡 B 命中）
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: p1x, spawnPosY: p1y) }
                );
        var metrics = new SimMetricsSink();
        // t=0: 泡 A 放在 (3,1)，威力 2 -> 覆盖 (3,3)
        sim.RegisterBomb(bombId: 10, ownerSlotId: 0, row: 3, col: 1, power: 2, fuseMs: 1_000L);
        // t=0: 泡 B 放在 (3,3)，威力 2 -> 覆盖 (3,5)，自身引信高达 5000ms
        sim.RegisterBomb(bombId: 11, ownerSlotId: 0, row: 3, col: 3, power: 2, fuseMs: 5_000L);
        // 危险时间图应提前预测出连锁：(3,5) 的危险时间收敛为 1000ms
        var view = sim.ObservationView(1);
        Assert.Equal(1_000, view.DangerAt(3, 5));
        // 推进 990ms（30 ticks × 33ms）：两泡都未爆
        for (var repeatIndex = 0; repeatIndex < 30; repeatIndex++) {
            sim.Step(33L, metrics);
        }
        Assert.Equal(2, sim.ActiveBombCount);
        Assert.False(sim.Slots[1].IsTrapped);
        // 再推 1 tick (+33ms -> t=1023ms)：泡 A 引爆并同帧连锁引爆泡 B，火焰击中 (3,5) 困住 slot 1！
        sim.Step(33L, metrics);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.True(sim.Board.IsCellOnFlame(3, 5, sim.NowMs), "连锁水柱必须延伸到 (3,5)");
        Assert.True(sim.Slots[1].IsTrapped, "slot 1 应被连锁火焰困住");
        Assert.Equal(1, metrics.TrapsInflicted[0]);
        Assert.Equal(1, metrics.TrapsSuffered[1]);
    }

    // 原测试：duplicate pickup report grows stats only once
    [Fact]
    public void DuplicatePickupReportGrowsStatsOnlyOnce() {
        var sim = new BattleSimulation(width: 7, height: 7);
        var (p0x, p0y) = Px(2, 2);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        var powerBefore = sim.Slots[0].Stats.BombPower;
        Assert.True(sim.Board.AddGroundItem(itemSeq: 600, row: 2, col: 3, itemType: 1, nowMs: 0L), "Power +1 落地");
        sim.EatGroundItem(0, 2, 3, 600, 1);
        Assert.Equal(powerBefore + 1, sim.Slots[0].Stats.BombPower);
        Assert.True(sim.Board.ItemSeqAt(2, 3) < 0, "拾取后格子必须清空");
        // 多端/Bot 抢吃或重复/迟到上报同一条 C→S op 110：格子已空，只回显不再加属性
        sim.EatGroundItem(0, 2, 3, 600, 1);
        Assert.Equal(powerBefore + 1, sim.Slots[0].Stats.BombPower);
    }

    // 原测试：pickup of board item with unknown server type still applies caller itemType once
    [Fact]
    public void PickupOfBoardItemWithUnknownServerTypeStillAppliesCallerItemTypeOnce() {
        var sim = new BattleSimulation(width: 7, height: 7);
        var (p0x, p0y) = Px(2, 2);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        var powerBefore = sim.Slots[0].Stats.BombPower;
        // 模拟服务端仅知格子有道具序号但未掌握类型（例如 onClientReportedGroundItem 未命中预计算表，itemType = -1）
        Assert.True(sim.Board.AddGroundItem(itemSeq: 601, row: 2, col: 3, itemType: -1, nowMs: 0L));
        var effective = sim.EatGroundItem(0, 2, 3, 601, 1);
        Assert.Equal(1, effective);
        Assert.Equal(powerBefore + 1, sim.Slots[0].Stats.BombPower);
        Assert.True(sim.Board.ItemSeqAt(2, 3) < 0, "拾取后格子必须清空");
        // 格子已空后的第二次上报（removedType == -2）不得再次加属性
        sim.EatGroundItem(0, 2, 3, 601, 1);
        Assert.Equal(powerBefore + 1, sim.Slots[0].Stats.BombPower);
    }

    // 原测试：box destruction reveals hidden item and actor picks it up to grow stats
    [Fact]
    public void BoxDestructionRevealsHiddenItemAndActorPicksItUpToGrowStats() {
        var grid = OpenGrid(setup: g => {
        g[2 * 7 + 3] = new InitialCellTile(TileKind.Box, Durability: 1);
            });
        var hiddenArr = new PrecomputedItemEntry?[7 * 7];
        hiddenArr[2 * 7 + 3] = new PrecomputedItemEntry(ItemSeq: 5, ItemType: 1, Row: 2, Col: 3); // Power +1
        var precomputed = new PrecomputedMapItems(InitialGroundItems: [], CellHiddenItems: hiddenArr, ItemTypeBySeq: new Dictionary<int, int> { [5] = 1 });
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(bombFuseMs: 500L, flameWindowMs: 200L));
        var (p0x, p0y) = Px(2, 2);
        var (p1x, p1y) = Px(6, 6);
        sim.Reset(
                    initialTiles: grid,
                    precomputedItems: precomputed,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0, spawnPosX: p1x, spawnPosY: p1y) }
                );
        var metrics = new SimMetricsSink();
        var powerBefore = sim.Slots[0].Stats.BombPower;
        // 在 (2,1) 放一颗威力 2 的泡炸开 (2,3) 的箱子，同时 slot 0 先站到安全的 (1,2)
        sim.Slots[0].PosX = Px(1, 2).Item1;
        sim.Slots[0].PosY = Px(1, 2).Item2;
        sim.Slots[0].GridRow = 1;
        sim.Slots[0].GridCol = 2;
        sim.RegisterBomb(bombId: 1, ownerSlotId: 0, row: 2, col: 1, power: 2, fuseMs: 300L);
        // 推进 600ms 让炸弹爆炸并等火焰散去
        for (var repeatIndex = 0; repeatIndex < 20; repeatIndex++) {
            sim.Step(30L, metrics);
        }
        Assert.True(sim.Board.IsWalkable(2, 3), "箱子应已被炸毁");
        Assert.Equal(1, metrics.BoxesDestroyed[0]);
        Assert.Equal(5, sim.Board.ItemSeqAt(2, 3));
        // 控制 slot 0 向下走一格到 (2,2) 再向右走一格到 (2,3) 拾取道具（5 档移速 5px/30ms -> 8 tick = 40px）
        sim.SetIntent(0, BotMoveDirection.Down, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 8; repeatIndex++) {
            sim.Step(30L, metrics);
        }
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 8; repeatIndex++) {
            sim.Step(30L, metrics);
        }
        Assert.Equal(powerBefore + 1, sim.Slots[0].Stats.BombPower);
        Assert.Equal(-1, sim.Board.ItemSeqAt(2, 3));
        Assert.Equal(1, metrics.ItemsPicked[0]);
    }

    // 原测试：ally touch rescues trapped teammate, enemy touch kills, and timeout kills trapped actor
    [Fact]
    public void AllyTouchRescuesTrappedTeammateEnemyTouchKillsAndTimeoutKillsTrappedActor() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(trappedTimeoutMs: 1_000L, gameOverDelayMs: 0L));
        var (p0x, p0y) = Px(3, 3);
        var (p1x, p1y) = Px(3, 4); // 队友在右侧 1 格
        var (p2x, p2y) = Px(6, 6); // 敌人在远处
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 0, spawnPosX: p1x, spawnPosY: p1y), new SimSlotSpec(slotId: 2, teamId: 1, spawnPosX: p2x, spawnPosY: p2y) }
                );
        var metrics = new SimMetricsSink();
        // 1) 困住 slot 0，队友 slot 1 向左走碰触救起
        Assert.True(sim.TrapActor(0, sink: metrics));
        Assert.True(sim.Slots[0].IsTrapped);
        sim.SetIntent(1, BotMoveDirection.Left, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 5; repeatIndex++) {
            sim.Step(33L, metrics);
        }
        Assert.False(sim.Slots[0].IsTrapped, "同队靠近应救起受困队友");
        Assert.Equal(1, metrics.Rescues[1]);
        // 2) 困住敌人 slot 2 且无人施救 -> 1000ms 超时自动阵亡并判定 team 0 胜
        sim.ClearIntents();
        Assert.True(sim.TrapActor(2, sink: metrics));
        for (var repeatIndex = 0; repeatIndex < 35; repeatIndex++) {
            if (!sim.IsFinished) sim.Step(33L, metrics);
        }
        Assert.False(sim.Slots[2].IsAlive);
        Assert.True(sim.IsFinished);
        Assert.Equal(new SimMatchOutcome.TeamWin(0), sim.Outcome);
    }

    // 原测试：dual kill within gameOverDelayMs buffer upgrades team win to draw
    [Fact]
    public void DualKillWithinGameOverDelayMsBufferUpgradesTeamWinToDraw() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(gameOverDelayMs: 500L));
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(1, 1).Item1, spawnPosY: Px(1, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(5, 5).Item1, spawnPosY: Px(5, 5).Item2) }
                );
        sim.KillActor(1);
        Assert.Equal(SimPhase.PendingResult, sim.Phase);
        Assert.Equal(new SimMatchOutcome.TeamWin(0), sim.PendingOutcome);
        // 在 500ms 缓冲期内，slot 0 也阵亡 -> 升级为平局
        sim.Step(100L);
        sim.KillActor(0);
        Assert.Equal(SimMatchOutcome.Draw, sim.PendingOutcome);
        // 推进越过 500ms 缓冲 -> 终局为平局
        for (var repeatIndex = 0; repeatIndex < 15; repeatIndex++) {
            sim.Step(33L);
        }
        Assert.True(sim.IsFinished);
        Assert.Equal(SimMatchOutcome.Draw, sim.Outcome);
    }

    // 原测试：zero-allocation observationView reflects real Village10 template, bombs and dangerMap
    [Fact]
    public void ZeroAllocationObservationViewReflectsRealVillage10TemplateBombsAndDangerMap() {
        var tpl = MapCatalog.ByName["Village10"];
        var sim = BattleSimulation.FromMapTemplate(
                    template: tpl,
                    mapId: MapCatalog.RefByName("Village10")?.MapId ?? 0,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0), new SimSlotSpec(slotId: 1, teamId: 1) },
                    randomSeed: 42
                );
        sim.TryPlaceBotBomb(0);
        sim.Step(33L);
        var view = sim.ObservationView(0);
        Assert.Equal(sim.NowMs, view.NowMs);
        Assert.Equal(sim.ElapsedMs, view.ElapsedMs);
        Assert.Equal(0, view.SelfSlotId);
        Assert.Equal(0, view.SelfTeamId);
        Assert.Equal(1, view.BombCount);
        Assert.Equal(sim.Slots[0].GridRow, view.SelfGridRow);
        Assert.Equal(sim.Slots[0].GridCol, view.SelfGridCol);
        Assert.True(view.HasBombAt(view.BombRowAt(0), view.BombColAt(0)));
        Assert.True(view.DangerAt(view.BombRowAt(0), view.BombColAt(0)) >= 0);
        for (int r = 0, rLimit = view.BoardRows; r < rLimit; r++) {
            for (int c = 0, cLimit = view.BoardCols; c < cLimit; c++) {
                Assert.Equal(sim.Board.TileKindAt(r, c), view.TileKindAt(r, c));
                Assert.Equal(sim.HasActiveBombAt(r, c), view.HasBombAt(r, c));
                Assert.Equal(sim.Board.ItemTypeAt(r, c), view.ItemTypeAt(r, c));
            }
        }
    }

    // 原测试：resetFromMapTemplate restores cached tiles, resolves missing spawns, and rejects size mismatch
    [Fact]
    public void ResetFromMapTemplateRestoresCachedTilesResolvesMissingSpawnsAndRejectsSizeMismatch() {
        var tpl = MapCatalog.ByName["Village10"];
        var mapId = MapCatalog.RefByName("Village10")?.MapId ?? 0;
        var boxCell = (Enumerable.Range(0, (tpl.Height) - (0))).SelectMany(r => (Enumerable.Range(0, (tpl.Width) - (0))).Select(c => (r, c)).ToList()).First(it => { var (r, c) = it; return tpl.InitialTileAt(r, c).Destructible; });
        var sim = new BattleSimulation(width: tpl.Width, height: tpl.Height, mapId: mapId);
        var explicitPx = (80, 119);
        var specs = new[] { new SimSlotSpec(slotId: 0, teamId: 0), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: explicitPx.Item1, spawnPosY: explicitPx.Item2) };
        sim.ResetFromMapTemplate(template: tpl, slotSpecs: specs, randomSeed: 123, mapId: mapId);
        // 未显式指定坐标的槽位由模板出生点补全；显式指定的原样保留
        var expectedSpawn0 = tpl.SpawnCell(0)!.ToBomberPixel();
        Assert.Equal(expectedSpawn0.Item1, sim.Slots[0].PosX);
        Assert.Equal(expectedSpawn0.Item2, sim.Slots[0].PosY);
        Assert.Equal(explicitPx.Item1, sim.Slots[1].PosX);
        Assert.Equal(explicitPx.Item2, sim.Slots[1].PosY);
        // 炸毁箱子后再次复用同一模板重置，缓存初始地形必须原样恢复箱子
        Assert.False(sim.Board.IsWalkable(boxCell.Item1, boxCell.Item2));
        sim.OnBoxDestroyed(boxCell.Item1, boxCell.Item2);
        Assert.True(sim.Board.IsWalkable(boxCell.Item1, boxCell.Item2));
        sim.ResetFromMapTemplate(template: tpl, slotSpecs: specs, randomSeed: 123, mapId: mapId);
        Assert.False(sim.Board.IsWalkable(boxCell.Item1, boxCell.Item2), "复用模板 reset 后箱子必须恢复");
        // 尺寸不匹配的模板应立即拒绝
        var smallSim = new BattleSimulation(width: 7, height: 7);
        Assert.Throws<ArgumentException>(() => smallSim.ResetFromMapTemplate(template: tpl, slotSpecs: specs, randomSeed: 1));
    }

    // 原测试：observationView exposes P0 flame, obstacle, durability, stats, timers, vehicle and moving bomb states
    [Fact]
    public void ObservationViewExposesP0FlameObstacleDurabilityStatsTimersVehicleAndMovingBombStates() {
        var grid = OpenGrid(setup: g => {
        g[2 * 7 + 3] = new InitialCellTile(TileKind.Box, Durability: 2);
        g[2 * 7 + 4] = new InitialCellTile(TileKind.Wall);
            });
        var customConfig = new SimConfig(bombFuseMs: 2_400L, flameWindowMs: 600L, minBombCooldownMs: 400L, trappedTimeoutMs: 5_000L, dismountInvulnMs: 1_500L);
        var sim = new BattleSimulation(width: 7, height: 7);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0, spawnPosX: Px(5, 5).Item1, spawnPosY: Px(5, 5).Item2) },
                    config: customConfig,
                    startNowMs: 1_000L
                );
        var view = sim.ObservationView(0);
        // 1) 仿真时序常量与 reset 同步更新 board.flameWindowMs
        Assert.Equal(2_400L, view.BombFuseMs);
        Assert.Equal(600L, view.FlameWindowMs);
        Assert.Equal(400L, view.MinBombCooldownMs);
        Assert.Equal(600L, sim.Board.FlameWindowMs);
        // 2) 方块耐久、地面陷阱与穿箱载具通行判定
        Assert.Equal(2, view.TileHpAt(2, 3));
        Assert.Equal(0, view.TileHpAt(2, 4));
        Assert.False(view.HasObstacleAt(4, 4));
        Assert.Equal(-1, view.ObstacleTypeAt(4, 4));
        sim.Board.SetObstacle(4, 4, obstacleType: 3);
        Assert.True(view.HasObstacleAt(4, 4));
        Assert.Equal(3, view.ObstacleTypeAt(4, 4));
        Assert.False(view.SelfCanPassBox);
        Assert.False(view.IsPassableForSlot(0, 2, 3));
        var passBoxVehicle = BattleAttrCatalog.ItemSpecs.First(it => BattleAttrCatalog.ShipSpecForItem(it.ItemType)?.CanPassBox == true);
        sim.ApplyItemToSlot(0, passBoxVehicle.ItemType);
        Assert.True(view.SelfIsRiding);
        Assert.True(view.SelfCanPassBox);
        Assert.True(view.IsPassableForSlot(0, 2, 3));
        Assert.False(view.IsPassableForSlot(0, 2, 4), "穿箱载具仍不可穿不可破坏墙体");
        // 下马触发无敌保护窗口（本用例聚焦无敌窗口与放泡冷却联动，显式设 lockMs=0）
        Assert.True(sim.DismountActor(0, lockMs: 0L));
        Assert.False(view.SelfIsRiding);
        Assert.Equal(1_500L, view.SelfInvulnRemainingMs);
        Assert.Equal(1_500L, view.SlotInvulnRemainingMs(0));
        Assert.Equal(0L, view.SelfRideAnimLockRemainingMs);
        // 3) 角色属性上限、被动能力、朝向与放泡冷却
        var baseStats = BattleAttrCatalog.BomberStats(0);
        Assert.Equal(baseStats.MaxBomb, view.SelfMaxBombCapacity);
        Assert.Equal(baseStats.MaxPower, view.SelfMaxBombPower);
        Assert.Equal(baseStats.InitSpeed, view.SelfSpeedLevel);
        Assert.Equal(baseStats.MaxSpeed, view.SelfMaxSpeedLevel);
        Assert.Equal(BotMoveDirection.Down, view.SelfFacingDir);
        Assert.True(view.SelfCanPlaceBombNow);
        Assert.Equal(0L, view.SelfBombCooldownRemainingMs);
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: true);
        sim.Step(100L);
        Assert.Equal(BotMoveDirection.Right, view.SelfFacingDir);
        Assert.Equal(1_400L, view.SelfInvulnRemainingMs);
        Assert.Equal(400L, view.SelfBombCooldownRemainingMs);
        Assert.False(view.SelfCanPlaceBombNow);
        Assert.Equal(1, view.BombCount);
        Assert.False(view.BombIsMovingAt(0));
        Assert.Equal(customConfig.DefaultLandingFuseMs, view.BombLandingFuseMsAt(0));
        // 踢/滑行水泡状态暴露
        var bombId = view.BombIdAt(0);
        Assert.True(sim.MoveBomb(bombId, toRow: 2, toCol: 2, moveDurationMs: 250L));
        Assert.True(view.BombIsMovingAt(0));
        Assert.Equal(250L, view.BombRemainingMsAt(0));
        // 4) 受困倒计时与单格火焰剩余时间
        Assert.Equal(0L, view.SlotTrappedRemainingMs(1));
        Assert.True(sim.TrapActor(1));
        Assert.Equal(5_000L, view.SlotTrappedRemainingMs(1));
        sim.ExplodeAt(centerRow: 0, centerCol: 0, power: 1);
        Assert.Equal(600, view.FlameRemainingMsAt(0, 0));
        sim.SyncClock(sim.NowMs + 250L);
        Assert.Equal(350, view.FlameRemainingMsAt(0, 0));
        Assert.Equal(4_750L, view.SlotTrappedRemainingMs(1));
        Assert.Equal(150L, view.SelfBombCooldownRemainingMs);
    }

    // 原测试：stepSingleActorIntent places bomb at observed cell before crossing boundary
    [Fact]
    public void StepSingleActorIntentPlacesBombAtObservedCellBeforeCrossingBoundary() {
        var sim = new BattleSimulation(width: 15, height: 13);
        sim.Reset(
                    initialTiles: Enumerable.Range(0, 15 * 13).Select(it => InitialCellTile.Empty).ToArray(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: 499, spawnPosY: 1 * 40 + 39), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: 0, spawnPosY: 39) }
                ); // 紧贴 col=12 右边界（posX=499 -> pixelToGridCol=12，右移 5px 即跨入 col=13）
        Assert.Equal(1, sim.Slots[0].GridRow);
        Assert.Equal(12, sim.Slots[0].GridCol);
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: true);
        sim.Step(33L);
        // 水泡必须落在决策时观测到的 (1,12)，而非先跨界后的逃生格 (1,13)
        var view = sim.ObservationView(0);
        Assert.Equal(1, view.BombCount);
        Assert.Equal(1, view.BombRowAt(0));
        Assert.Equal(12, view.BombColAt(0));
        // 角色同帧应顺利向右移动跨入 (1,13) 逃离自身水泡，不被新泡阻挡
        Assert.True(sim.Slots[0].PosX > 499, "放泡后应同帧向逃生方向继续移动");
        Assert.Equal(13, sim.Slots[0].GridCol);
    }

    // 原测试：server tick interval and speed levels match CA_exe 30ms client stepping without turn pullback
    [Fact]
    public void ServerTickIntervalAndSpeedLevelsMatchCAExe30msClientSteppingWithoutTurnPullback() {
        Assert.Equal(30L, BattleConfig.TickIntervalMs);
        Assert.Equal(30L, SimConfig.ClientTickMs);
        Assert.Equal(30L, SimConfig.DefaultTickMs);
        Assert.Equal(133L, BattleAttrCatalog.SpeedLevelToPxPerSec(4));
        Assert.Equal(167L, BattleAttrCatalog.SpeedLevelToPxPerSec(5));
        Assert.Equal(200L, BattleAttrCatalog.SpeedLevelToPxPerSec(6));
        Assert.Equal(333L, BattleAttrCatalog.SpeedLevelToPxPerSec(10));
        // 验证各移速档位在 30ms tick 下每帧精准推进 speedLevel 像素，且不规则步长长期无漂移
        foreach (var level in new[] { 4, 5, 7, 10 }) {
            var sim2 = new BattleSimulation(width: 15, height: 13);
            sim2.Reset(
                            initialTiles: Enumerable.Range(0, 15 * 13).Select(it => InitialCellTile.Empty).ToArray(),
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: 40, spawnPosY: 79) }
                        );
            sim2.Slots[0].Stats.SpeedLevel = level;
            sim2.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
            for (var repeatIndex = 0; repeatIndex < 10; repeatIndex++) {
                sim2.Step(30L);
            }
            Assert.Equal(40 + level * 10, sim2.Slots[0].PosX);
        }
        // 模拟客户端 sub_4618B1 + CGOBomber_Update (30ms/tick 移动 speedLevel px) 接收服务端位置并由横转纵，验证零回退
        var sim = new BattleSimulation(width: 15, height: 13);
        sim.Reset(
                    initialTiles: Enumerable.Range(0, 15 * 13).Select(it => InitialCellTile.Empty).ToArray(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: 40, spawnPosY: 79) }
                );
        var speedLevel = sim.Slots[0].Stats.EffectiveSpeedLevel;
        var clientX = 40;
        var clientY = 79;
        var clientAction = BotMoveDirection.Down.IdleAction;
        var targetX = clientX;
        var targetY = clientY;
        var lerping = false;
        void OnClientReceiveUdp(int pktAction, int pktX, int pktY) {
            var manhattan = Math.Abs(pktX - clientX) + Math.Abs(pktY - clientY);
            targetX = pktX;
            targetY = pktY;
            if (manhattan >= 10 * speedLevel) {
                clientX = pktX;
                clientY = pktY;
                clientAction = pktAction;
                lerping = false;
                return;
            }
            if (clientAction != pktAction) {
                clientAction = pktAction;
                lerping = true;
            } else if ((pktAction >= 20 && pktAction <= 23)) {
                var aligned = (pktAction == 20 || pktAction == 22 ? clientY == pktY : clientX == pktX);
                if (!aligned) lerping = true;
            }
        }
        void StepClient30ms() {
            var budget = speedLevel;
            if (lerping) {
                var dx = Math.Abs(targetX - clientX);
                var dy = Math.Abs(targetY - clientY);
                if (dx == 0 && dy == 0) {
                    lerping = false;
                } else {
                    var lerpBudget = 5 * speedLevel / 4;
                    var stepX = Math.Min(Math.Max((dx * lerpBudget / (dx + dy) + 1), 1), dx);
                    var stepY = Math.Min(Math.Max((dy * lerpBudget / (dx + dy) + 1), 1), dy);
                    if (dx > 0) clientX += (targetX > clientX ? stepX : -stepX);
                    if (dy > 0) clientY += (targetY > clientY ? stepY : -stepY);
                    budget = Math.Max((budget - ((dx > 0 ? stepX : 0)) - ((dy > 0 ? stepY : 0))), 0);
                    if (clientX == targetX && clientY == targetY) lerping = false;
                }
            }
            if (clientAction == 20) {
                clientX -= budget;
            }
            else if (clientAction == 21) {
                clientY -= budget;
            }
            else if (clientAction == 22) {
                clientX += budget;
            }
            else if (clientAction == 23) {
                clientY += budget;
            }
        }
        // 先连续向右走 60 帧 (1.8s，约 7.5 格)，再转身向下走 30 帧
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 60; repeatIndex++) {
            sim.Step(30L);
            OnClientReceiveUdp(sim.Slots[0].Action, sim.Slots[0].PosX, sim.Slots[0].PosY);
            StepClient30ms();
        }
        var xBeforeTurn = clientX;
        Assert.Equal(sim.Slots[0].PosX, clientX);
        sim.SetIntent(0, BotMoveDirection.Down, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 30; repeatIndex++) {
            sim.Step(30L);
            OnClientReceiveUdp(sim.Slots[0].Action, sim.Slots[0].PosX, sim.Slots[0].PosY);
            StepClient30ms();
            Assert.Equal(xBeforeTurn, clientX);
        }
    }

    // 原测试：eaten droppable items are recorded and dropped onto valid empty floor tiles on death
    [Fact]
    public void EatenDroppableItemsAreRecordedAndDroppedOntoValidEmptyFloorTilesOnDeath() {
        Assert.True(BattleAttrCatalog.IsDroppableOnDeath(0), "ItemBomb 必须可爆出");
        Assert.True(BattleAttrCatalog.IsDroppableOnDeath(1), "ItemFire 必须可爆出");
        Assert.False(BattleAttrCatalog.IsDroppableOnDeath(38), "LucciBronze (extra2=1) 死亡不得爆出");
        Assert.False(BattleAttrCatalog.IsDroppableOnDeath(134), "QuestionMark (extra2=1) 死亡不得爆出");
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(enableDeathItemDrop: true, deathDropPercent: 100));
        var grid = OpenGrid(setup: g => {
        // 放两处墙体，确认落点绝不选到墙上
        g[0 * 7 + 0] = new InitialCellTile(TileKind.Wall);
        g[1 * 7 + 1] = new InitialCellTile(TileKind.Box, Durability: 1);
            });
        var (p0x, p0y) = Px(0, 1);
        var (p1x, p1y) = Px(3, 3);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0, spawnPosX: p1x, spawnPosY: p1y) }
                );
        // 在地上放置阻碍，确认爆落避开炸弹、障碍物与现存道具格
        sim.RegisterBomb(bombId: 100, ownerSlotId: 0, row: 2, col: 3, power: 1);
        sim.Board.SetObstacle(row: 4, col: 3, obstacleType: 3);
        Assert.True(sim.Board.AddGroundItem(itemSeq: 50, row: 5, col: 5, itemType: 2, nowMs: 0L));
        // 槽位 1 吃入 2 件常规道具 (seq=10/11) + 2 件 extra2!=0 不爆落道具 (seq=12/13)
        Assert.True(sim.Board.AddGroundItem(itemSeq: 10, row: 3, col: 4, itemType: 0, nowMs: 0L));
        Assert.True(sim.Board.AddGroundItem(itemSeq: 11, row: 3, col: 5, itemType: 1, nowMs: 0L));
        Assert.True(sim.Board.AddGroundItem(itemSeq: 12, row: 3, col: 6, itemType: 38, nowMs: 0L));
        Assert.True(sim.Board.AddGroundItem(itemSeq: 13, row: 4, col: 4, itemType: 134, nowMs: 0L));
        sim.EatGroundItem(1, 3, 4, 10, 0);
        sim.EatGroundItem(1, 3, 5, 11, 1);
        sim.EatGroundItem(1, 3, 6, 12, 38);
        sim.EatGroundItem(1, 4, 4, 13, 134);
        Assert.Equal(2, sim.Slots[1].EatenItemCount);
        var droppedEvents = new List<SimDeathDropEntry>();
        var sink = new TestBattleEventSink { OnItemDropped = (slotId, itemSeq, itemType, row, col) => {
        Assert.Equal(1, slotId);
        droppedEvents.Add(new SimDeathDropEntry(itemSeq, itemType, row, col));
        } };
        Assert.True(sim.KillActor(slotId: 1, killerSlotId: 0, sink: sink));
        Assert.Equal(0, sim.Slots[1].EatenItemCount);
        Assert.Equal(2, droppedEvents.Count);
        Assert.Equal(new HashSet<int> { 10, 11 }, droppedEvents.Select(it => it.ItemSeq).ToList().ToHashSet());
        Assert.Equal(2, droppedEvents.Select(it => (it.Row, it.Col)).ToList().ToHashSet().Count);
        foreach (var d in droppedEvents) {
            Assert.False(d.Row == 3 && d.Col == 3, "不能落在死者自己格子 (3,3)");
            Assert.True(sim.Board.IsWalkable(d.Row, d.Col), "落点必须是可通行地板");
            Assert.False(sim.HasActiveBombAt(d.Row, d.Col), "落点不能有活跃水泡");
            Assert.True(sim.Board.ObstacleTypeAt(d.Row, d.Col) < 0, "落点不能有障碍物");
            Assert.False(d.Row == 5 && d.Col == 5, "不能覆盖原有地面道具");
            Assert.Equal(d.ItemSeq, sim.Board.ItemSeqAt(d.Row, d.Col));
            Assert.Equal(d.ItemType, sim.Board.ItemTypeAt(d.Row, d.Col));
        }
        // drainDeathDrops 一次性取出并清空
        var drained = sim.DrainDeathDrops(1);
        Assert.Equal(2, drained.Count);
        Assert.True(sim.DrainDeathDrops(1).Count == 0);
        // 存活的 slot 0 可以重新吃掉爆出来的 seq=10 并继续记入自身吃过的列表
        var capBefore = sim.Slots[0].Stats.BombCapacity;
        var d0 = droppedEvents.First(it => it.ItemSeq == 10);
        sim.EatGroundItem(0, d0.Row, d0.Col, d0.ItemSeq, -1);
        Assert.Equal(capBefore + 1, sim.Slots[0].Stats.BombCapacity);
        Assert.Equal(1, sim.Slots[0].EatenItemCount);
        Assert.Equal(10, sim.Slots[0].EatenItemSeqs[0]);
    }

    // 原测试：pin tile detonates stationary and moving bombs immediately without harming walking actors
    [Fact]
    public void PinTileDetonatesStationaryAndMovingBombsImmediatelyWithoutHarmingWalkingActors() {
        var sim = new BattleSimulation(width: 7, height: 7);
        var grid = OpenGrid(setup: g => {
        g[3 * 7 + 3] = new InitialCellTile(TileKind.Empty, IsPinTile: true);
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Box, Durability: 1);
        g[1 * 7 + 5] = new InitialCellTile(TileKind.Empty, IsPinTile: true);
            });
        var (p0x, p0y) = Px(3, 3);
        var (p1x, p1y) = Px(0, 0);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0, spawnPosX: p1x, spawnPosY: p1y) }
                );
        // 角色仅踩过/停在钉子格上（无水泡）不会受伤或受困
        for (var repeatIndex = 0; repeatIndex < 10; repeatIndex++) {
            sim.Step(30L);
        }
        Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, "单独踩固定钉子不得伤人");
        // 1) 在钉子格上放泡：下一帧即爆并炸毁邻格箱子 (3,4)
        var explodedCount = 0;
        var sink = new TestBattleEventSink { OnBombExploded = (bombId, ownerSlotId, row, col, power) => {
        if (row == 3 && col == 3) explodedCount++;
        } };
        var bombId = sim.PlaceBotBomb(slotId: 0, row: 3, col: 3, power: 2, sink: sink);
        Assert.True(bombId >= 0);
        sim.Step(16L, sink);
        Assert.Equal(1, explodedCount);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.Equal(TileKind.Empty, sim.Board.TileKindAt(3, 4));
        // 2) 踢/抛移动泡落地在钉子格 (1,5)：到达后同帧立即引爆，不等 2000ms landingFuse
        var movingExploded = false;
        var moveSink = new TestBattleEventSink { OnBombExploded = (bombId, ownerSlotId, row, col, power) => {
        if (row == 1 && col == 5) movingExploded = true;
        } };
        sim.RegisterBomb(bombId: 200, ownerSlotId: 1, row: 1, col: 2, power: 1, fuseMs: 2_800L, landingFuseMs: 2_000L);
        Assert.True(sim.MoveBomb(bombId: 200, toRow: 1, toCol: 5, moveDurationMs: 100L));
        sim.Step(50L, moveSink);
        Assert.False(movingExploded, "飞行途中未落地前不得引爆");
        sim.Step(50L, moveSink);
        Assert.True(movingExploded, "落地到钉子格后必须同帧立即引爆，不得再等 landingFuse");
    }

    // 原测试：bot avoids placing suicide bomb on pin tile via SpaceTimeGrid
    [Fact]
    public void BotAvoidsPlacingSuicideBombOnPinTileViaSpaceTimeGrid() {
        var sim = new BattleSimulation(width: 7, height: 7);
        var grid = OpenGrid(setup: g => {
        g[3 * 7 + 3] = new InitialCellTile(TileKind.Empty, IsPinTile: true);
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Box, Durability: 1);
            });
        var (p0x, p0y) = Px(3, 3);
        var (p1x, p1y) = Px(0, 0);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0, spawnPosX: p0x, spawnPosY: p0y), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0, spawnPosX: p1x, spawnPosY: p1y) }
                );
        var obs = sim.ObservationView(0);
        Assert.True(obs.IsPinTileAt(3, 3));
        var stGrid = new BotSpaceTimeGrid();
        var selfCell = 3 * 7 + 3;
        Assert.True(stGrid.Build(obs, extraCell1: selfCell, extraPower1: 1, extraFuseMs1: 2_800, extraOwner1: 0));
        Assert.Equal(0, stGrid.BombExplodeMs[0]);
        Assert.True(stGrid.IsUnsafeBucketRange(selfCell, 0, 1), "钉子格自身在 t=0..100ms 必须判定危险");
        var brain = new TacticalBotBrain();
        var intent = brain.DecideBattle(obs);
        Assert.False(intent.PlaceBomb, "Bot 站在钉子格上绝不能放泡自杀");
    }

    // 原测试：invalidateEatenItemSeq removes overwritten seq and avoids stale death drops
    [Fact]
    public void InvalidateEatenItemSeqRemovesOverwrittenSeqAndAvoidsStaleDeathDrops() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(enableDeathItemDrop: true, deathDropPercent: 100));
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(1, 1).Item1, spawnPosY: Px(1, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(5, 5).Item1, spawnPosY: Px(5, 5).Item2) }
                );
        Assert.True(sim.Board.AddGroundItem(itemSeq: 600, row: 1, col: 2, itemType: 1, nowMs: 0L));
        sim.EatGroundItem(0, 1, 2, 600, 1);
        Assert.Equal(1, sim.Slots[0].EatenItemCount);
        sim.InvalidateEatenItemSeq(600);
        Assert.Equal(0, sim.Slots[0].EatenItemCount);
        Assert.True(sim.KillActor(0));
        Assert.True(sim.DrainDeathDrops(0).Count == 0, "已失效的动态序号死亡时不得再次爆出");
    }

    // 原测试：enableChainDetonation chains all player and non-player bombs while false disables chaining
    [Fact]
    public void EnableChainDetonationChainsAllPlayerAndNonPlayerBombsWhileFalseDisablesChaining() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(enableChainDetonation: true, enableAutoOutcome: false));
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, isSimulated: false), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: true) }
                );
        // 1) advanceBombs 路径：t=1000ms 时 10(真人) 到期，同帧连锁 11(Bot)、12(非玩家槽 8) 与 13(真人)
        sim.RegisterBomb(bombId: 10, ownerSlotId: 0, row: 3, col: 1, power: 1, expireAtOverrideMs: 1_000L);
        sim.RegisterBomb(bombId: 11, ownerSlotId: 1, row: 3, col: 2, power: 1, expireAtOverrideMs: 2_800L);
        sim.RegisterBomb(bombId: 12, ownerSlotId: 8, row: 3, col: 3, power: 1, expireAtOverrideMs: 2_800L);
        sim.RegisterBomb(bombId: 13, ownerSlotId: 0, row: 3, col: 4, power: 1, expireAtOverrideMs: 2_800L);
        var detonated = new List<int>();
        var sink = new TestBattleEventSink { OnBombStateChanged = (bombId, ownerSlotId, newState) => {
        if (newState == 0) detonated.Add(bombId);
        } };
        sim.AdvanceBombsAt(1_000L, sink);
        Assert.Equal(new[] { 10, 11, 12, 13 }, detonated);
        Assert.Equal(0, sim.ActiveBombCount);
        // 2) explodeAt(applyChain = true) 路径：直接引爆 (1,1) 时同样连锁全部相邻泡 (21 Bot + 22 真人)
        detonated.Clear();
        sim.RegisterBomb(bombId: 21, ownerSlotId: 1, row: 1, col: 2, power: 1, expireAtOverrideMs: 3_000L);
        sim.RegisterBomb(bombId: 22, ownerSlotId: 0, row: 2, col: 1, power: 1, expireAtOverrideMs: 3_000L);
        sim.ExplodeAt(centerRow: 1, centerCol: 1, power: 1, nowMs: 1_100L, ownerSlotId: 0, sink: sink, applyChain: true);
        Assert.Equal(new[] { 22, 21 }, detonated);
        Assert.Equal(0, sim.ActiveBombCount);
        // 3) 关闭连锁时互不触发
        var noChainSim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(enableChainDetonation: false, enableAutoOutcome: false));
        noChainSim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, isSimulated: false), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: true) }
                );
        noChainSim.RegisterBomb(bombId: 30, ownerSlotId: 0, row: 3, col: 1, power: 2, expireAtOverrideMs: 1_000L);
        noChainSim.RegisterBomb(bombId: 31, ownerSlotId: 1, row: 3, col: 2, power: 2, expireAtOverrideMs: 2_800L);
        detonated.Clear();
        noChainSim.AdvanceBombsAt(1_000L, sink);
        Assert.Equal(new[] { 30 }, detonated);
        Assert.True(noChainSim.FindBombById(31) != null);
    }

    // 原测试：two-phase chain wave blocks chained flame at first box layer and applies single hit per multi-hp box
    [Fact]
    public void TwoPhaseChainWaveBlocksChainedFlameAtFirstBoxLayerAndAppliesSingleHitPerMultiHpBox() {
        var grid = OpenGrid(w: 8, h: 7, setup: g => {
        // 第一层 1HP 箱 (3,4) 与第二层 1HP 箱 (3,5)
        g[3 * 8 + 4] = new InitialCellTile(TileKind.Box, Durability: 1);
        g[3 * 8 + 5] = new InitialCellTile(TileKind.Box, Durability: 1);
        // 多耐久 2HP 箱 (1,4)，被同一波连锁两泡命中时整波仅应扣 1 点耐久
        g[1 * 8 + 4] = new InitialCellTile(TileKind.Box, Durability: 2);
            });
        var sim = new BattleSimulation(width: 8, height: 7, config: new SimConfig(enableChainDetonation: true, enableAutoOutcome: false));
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, isSimulated: false), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: true) }
                );
        // (3,1) power=5 与 (3,3) power=5 同波连锁：若不两阶段，(3,1) 先拆 (3,4) 后 (3,3) 会穿透炸掉 (3,5)
        sim.RegisterBomb(bombId: 10, ownerSlotId: 0, row: 3, col: 1, power: 5, expireAtOverrideMs: 1_000L);
        sim.RegisterBomb(bombId: 11, ownerSlotId: 0, row: 3, col: 3, power: 5, expireAtOverrideMs: 2_800L);
        sim.AdvanceBombsAt(1_000L);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.Equal(TileKind.Empty, sim.Board.TileKindAt(3, 4));
        Assert.Equal(TileKind.Box, sim.Board.TileKindAt(3, 5));
        Assert.False(sim.Board.IsCellOnFlame(3, 5, 1_000L), "同波水柱不得进入被首层箱阻挡后的 (3,5)");
        // explodeAt(applyChain=true) 同理：两泡 (1,1) 与 (1,3) 同波命中 2HP 箱 (1,4)，整波只扣 1 点耐久
        sim.RegisterBomb(bombId: 20, ownerSlotId: 1, row: 1, col: 3, power: 5, expireAtOverrideMs: 3_000L);
        sim.ExplodeAt(centerRow: 1, centerCol: 1, power: 5, nowMs: 1_500L, ownerSlotId: 0, applyChain: true);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.Equal(TileKind.Box, sim.Board.TileKindAt(1, 4));
        Assert.Equal(1, sim.Board.TileHpAt(1, 4));
    }

    // 原测试：registerLaunchedBomb handles pin truncation without state 1 and non-pin landing activation preserving total fuse
    [Fact]
    public void RegisterLaunchedBombHandlesPinTruncationWithoutState1AndNonPinLandingActivationPreservingTotalFuse() {
        var sim = new BattleSimulation(width: 9, height: 7, config: new SimConfig(bombFuseMs: 2_800L, launchedBombActivationDelayMs: 500L));
        var grid = OpenGrid(setup: g => {
        g[3 * 9 + 4] = new InitialCellTile(TileKind.Empty, IsPinTile: true);
            });
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, isSimulated: true), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: true) }
                );
        var stateEvents = new List<(int, int)>();
        var sink = new TestBattleEventSink { OnBombStateChanged = (bombId, ownerSlotId, newState) => {
        stateEvents.Add((bombId, newState));
        } };
        // 1) 未命中钉子的发射泡：飞行 500ms 触发 state=1 落地激活，总引信保持 2800ms
        var normalBomb = sim.RegisterLaunchedBomb(
                    bombId: 100,
                    ownerSlotId: 0,
                    originRow: 1,
                    originCol: 1,
                    landingRow: 1,
                    landingCol: 6,
                    power: 2
                );
        Assert.NotNull(normalBomb);
        Assert.Equal(1, normalBomb!.GridRow);
        Assert.Equal(6, normalBomb.GridCol);
        Assert.True(normalBomb.IsMoving);
        Assert.Equal(2_300L, normalBomb.LandingFuseMs);
        // 飞行未结束前，危险图仍按落地+剩余引信=2800ms 计
        Assert.Equal(2_800, sim.ObservationView(0).DangerAt(1, 6));
        sim.AdvanceBombsAt(499L, sink);
        Assert.True(stateEvents.Count == 0, "飞行未满 activationDelayMs 前不得触发 state=1");
        sim.AdvanceBombsAt(500L, sink);
        Assert.Equal(new[] { (100, 1) }, stateEvents);
        var activated = sim.FindBombById(100)!;
        Assert.False(activated.IsMoving);
        Assert.Equal(1, activated.State);
        sim.AdvanceBombsAt(2_799L, sink);
        Assert.NotNull(sim.FindBombById(100));
        sim.AdvanceBombsAt(2_800L, sink);
        Assert.Equal(new[] { (100, 1), (100, 0) }, stateEvents);
        Assert.Null(sim.FindBombById(100));
        // 2) 途中经过 (3,4) 钉子格的发射泡：截断到 (3,4) 且命中后只发 state=0（绝不发 state=1）
        stateEvents.Clear();
        var baseNow = sim.NowMs;
        var expectedHitMs = BattleSimulation.EstimateClientLaunchedBombPinHitMs(3, 1, 3, 7, 3, 4);
        var pinBomb = sim.RegisterLaunchedBomb(
                    bombId: 101,
                    ownerSlotId: 0,
                    originRow: 3,
                    originCol: 1,
                    landingRow: 3,
                    landingCol: 7,
                    power: 1
                );
        Assert.NotNull(pinBomb);
        Assert.Equal(3, pinBomb!.GridRow);
        Assert.Equal(4, pinBomb.GridCol);
        Assert.True(pinBomb.IsMoving);
        Assert.Equal(0L, pinBomb.LandingFuseMs);
        sim.AdvanceBombsAt(baseNow + expectedHitMs - 1L, sink);
        Assert.True(stateEvents.Count == 0);
        sim.AdvanceBombsAt(baseNow + expectedHitMs, sink);
        Assert.Equal(new[] { (101, 0) }, stateEvents);
        Assert.Null(sim.FindBombById(101));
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
