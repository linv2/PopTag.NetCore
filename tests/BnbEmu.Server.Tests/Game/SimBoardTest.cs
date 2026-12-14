// 移植自 BnbEmu test/kotlin/bnbemu/sim/SimBoardTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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

public sealed class SimBoardTest {
    private SimBoard BuildBoard(int width = 7, int height = 7, Action<InitialCellTile[]>? setup = null) {
        var setupResolved = setup ?? ((p0) => {

        });
        var grid = Enumerable.Range(0, width * height).Select(it => InitialCellTile.Empty).ToArray();
        setupResolved(grid);
        return new SimBoard(width: width, height: height).Apply(it => it.Reset(grid));
    }

    // 原测试：barbed wire blocks walking but lets flame through and cannot be destroyed
    [Fact]
    public void BarbedWireBlocksWalkingButLetsFlameThroughAndCannotBeDestroyed() {
        var board = BuildBoard(setup: g => {
        g[3 * 7 + 4] = new InitialCellTile(TileKind.BarbedWire, BlockTileId: 2240);
            });
        Assert.False(board.IsWalkable(3, 4));
        // 水柱从 (3,3) 打向右侧：必须穿过铁丝网并继续命中 (3,5)
        var cells = board.ComputeFlameCells(centerRow: 3, centerCol: 3, power: 3).ToHashSet();
        Assert.True(cells.Contains(board.CellIndex(3, 4)), "铁丝网格本身应被水柱覆盖");
        Assert.True(cells.Contains(board.CellIndex(3, 5)), "水柱应穿过铁丝网继续外扩");
        // 引爆后仍保持原地形（不可破坏）
        board.ExplodeAt(centerRow: 3, centerCol: 3, power: 3, nowMs: 1_000L);
        Assert.Equal(TileKind.BarbedWire, board.TileKindAt(3, 4));
    }

    // 原测试：flame propagation stops at WALL and BOX but passes through PASSABLE_HIDE
    [Fact]
    public void FlamePropagationStopsAtWALLAndBOXButPassesThroughPASSABLEHIDE() {
        var board = BuildBoard(setup: g => {
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Wall); // (3,4) 墙
        g[3 * 7 + 2] = new InitialCellTile(TileKind.Box, 1); // (3,2) 普通箱
        g[2 * 7 + 3] = new InitialCellTile(TileKind.PassableHide); // (2,3) 草丛
            });
        var cells = board.ComputeFlameCells(centerRow: 3, centerCol: 3, power: 3).ToHashSet();
        // 中心必中
        Assert.Contains(board.CellIndex(3, 3), cells);
        // 右侧被 (3,4) 墙挡住，墙和墙后 (3,5) 均不受火焰
        Assert.DoesNotContain(board.CellIndex(3, 4), cells);
        Assert.DoesNotContain(board.CellIndex(3, 5), cells);
        // 左侧被 (3,2) 箱子挡住，箱后 (3,1) 不受火焰
        Assert.DoesNotContain(board.CellIndex(3, 2), cells);
        Assert.DoesNotContain(board.CellIndex(3, 1), cells);
        // 上方草丛 (2,3) 可穿透，且继续传到 (1,3) 和 (0,3)
        Assert.Contains(board.CellIndex(2, 3), cells);
        Assert.Contains(board.CellIndex(1, 3), cells);
        Assert.Contains(board.CellIndex(0, 3), cells);
        // 下方空地传满 3 格到 (6,3)
        Assert.Contains(board.CellIndex(4, 3), cells);
        Assert.Contains(board.CellIndex(5, 3), cells);
        Assert.Contains(board.CellIndex(6, 3), cells);
    }

    private SimBomb SimBomb(int id, int ownerSlotId, int row, int col, long expireAtMs, int power) => new SimBomb().Apply(it => {
    it.Active = true;
    it.Id = id;
    it.OwnerSlotId = ownerSlotId;
    it.GridRow = row;
    it.GridCol = col;
    it.ExpireAtMs = expireAtMs;
    it.Power = power;
    it.State = 1;
        });

    // 原测试：computeDangerMap propagates chain-reaction explosion times across linked bombs
    [Fact]
    public void ComputeDangerMapPropagatesChainReactionExplosionTimesAcrossLinkedBombs() {
        var board = BuildBoard();
        var now = 10_000L;
        // 泡 A 在 (3,1) 500ms 后炸，威力 2 → 覆盖 (3,3)
        var bombA = SimBomb(id: 1, ownerSlotId: 0, row: 3, col: 1, expireAtMs: now + 500L, power: 2);
        // 泡 B 在 (3,3) 2400ms 后炸，威力 2 → 覆盖 (3,5)，但会被泡 A 连锁引爆，因此危险时间应收敛到 500ms
        var bombB = SimBomb(id: 2, ownerSlotId: 1, row: 3, col: 3, expireAtMs: now + 2400L, power: 2);
        // 泡 C 在 (5,5) 独立 1800ms 后炸，不受连锁影响
        var bombC = SimBomb(id: 3, ownerSlotId: 1, row: 5, col: 5, expireAtMs: now + 1800L, power: 1);
        var bombs = new[] { bombA, bombB, bombC };
        var danger = board.ComputeDangerMapInto(bombs, bombs.Length, now).ToArray();
        Assert.Equal(500, danger[board.CellIndex(3, 1)]);
        Assert.Equal(500, danger[board.CellIndex(3, 3)]);
        Assert.Equal(500, danger[board.CellIndex(3, 5)]);
        Assert.Equal(1800, danger[board.CellIndex(5, 5)]);
        Assert.Equal(SimBoard.DangerSafe, danger[board.CellIndex(0, 0)]);
    }

    // 原测试：dynamic box destroy, push and drill update walkability, obstacles and flame reach
    [Fact]
    public void DynamicBoxDestroyPushAndDrillUpdateWalkabilityObstaclesAndFlameReach() {
        var board = BuildBoard(setup: g => {
        g[2 * 7 + 2] = new InitialCellTile(TileKind.Box, 1);
        g[4 * 7 + 2] = new InitialCellTile(TileKind.MovableBox, 1);
            });
        board.SetObstacle(row: 2, col: 4, obstacleType: 3);
        Assert.False(board.IsWalkable(2, 2));
        board.OnBoxDestroyed(2, 2);
        Assert.True(board.IsWalkable(2, 2));
        board.OnBoxMoved(fromRow: 4, fromCol: 2, toRow: 4, toCol: 3);
        Assert.True(board.IsWalkable(4, 2));
        Assert.False(board.IsWalkable(4, 3));
        Assert.Equal(TileKind.MovableBox, board.TileKindAt(4, 3));
        Assert.Equal(3, board.ObstacleTypeAt(2, 4));
        board.OnDrill(2, 4, nowMs: 1_000L);
        Assert.Equal(-1, board.ObstacleTypeAt(2, 4));
    }

    // 原测试：ground items are destroyed by subsequent flames but not by same-tick spawn
    [Fact]
    public void GroundItemsAreDestroyedBySubsequentFlamesButNotBySameTickSpawn() {
        var board = BuildBoard();
        board.AddGroundItem(itemSeq: 10, row: 3, col: 4, itemType: 0, nowMs: 1_000L);
        board.AddGroundItem(itemSeq: 11, row: 3, col: 2, itemType: 1, nowMs: 2_000L);
        // nowMs = 2_000L 时在 (3,3) 引爆威力 2：
        // - item#10 (spawnedAt=1000 < 2000) 应被火焰烧毁
        // - item#11 (spawnedAt=2000 == nowMs) 不得被同刻引爆误烧
        board.ExplodeAt(centerRow: 3, centerCol: 3, power: 2, nowMs: 2_000L);
        Assert.Equal(-1, board.ItemSeqAt(3, 4));
        Assert.Equal(11, board.ItemSeqAt(3, 2));
        Assert.True(board.IsCellOnFlame(3, 4, nowMs: 2_200L));
        Assert.False(board.IsCellOnFlame(3, 4, nowMs: 2_600L));
    }

    // 原测试：actor battle stats grow on items and clamp to character max bounds
    [Fact]
    public void ActorBattleStatsGrowOnItemsAndClampToCharacterMaxBounds() {
        var stats = ActorBattleStats.FromBase(BattleAttrCatalog.BomberStats(0)); // Dao: speed 5..7, bomb 1..10, power 1..7
        Assert.Equal(1, stats.BombCapacity);
        Assert.Equal(1, stats.BombPower);
        Assert.Equal(5, stats.SpeedLevel);
        var initSpeedPx = stats.SpeedPxPerSec;
        stats.ApplyItem(0); // Bomb +1
        stats.ApplyItem(1); // Power +1
        stats.ApplyItem(2); // Speed +1
        stats.ApplyItem(3); // Kick
        Assert.Equal(2, stats.BombCapacity);
        Assert.Equal(2, stats.BombPower);
        Assert.Equal(6, stats.SpeedLevel);
        Assert.True(stats.CanKick);
        Assert.True(stats.SpeedPxPerSec > initSpeedPx);
        stats.ApplyItem(5); // MaxPower -> 7
        for (var repeatIndex = 0; repeatIndex < 10; repeatIndex++) {
            stats.ApplyItem(2);
        }
        // clamp to maxSpeed 7
        Assert.Equal(7, stats.BombPower);
        Assert.Equal(7, stats.SpeedLevel);
    }

    // 原测试：ground items match client single-slot, 139 protection, seq uniqueness, and exact seq removal
    [Fact]
    public void GroundItemsMatchClientSingleSlot139ProtectionSeqUniquenessAndExactSeqRemoval() {
        var board = BuildBoard(setup: g => {
        g[4 * 7 + 2] = new InitialCellTile(TileKind.MovableBox, 1);
            });
        // 1) 普通道具同格覆盖，旧 seq 被新 seq 顶掉后，用旧 seq 拾取不得误删同格新道具
        Assert.True(board.AddGroundItem(itemSeq: 10, row: 3, col: 3, itemType: 0, nowMs: 1_000L));
        Assert.True(board.AddGroundItem(itemSeq: 11, row: 3, col: 3, itemType: 1, nowMs: 2_000L));
        Assert.Equal(11, board.ItemSeqAt(3, 3));
        Assert.Equal(-2, board.RemoveGroundItemAt(3, 3, itemSeq: 10));
        Assert.Equal(11, board.ItemSeqAt(3, 3));
        Assert.Equal(1, board.RemoveGroundItemAt(3, 3, itemSeq: 11));
        Assert.Equal(-1, board.ItemSeqAt(3, 3));
        // 2) 未指定 itemSeq 时按格删除仍可清掉该格道具
        Assert.True(board.AddGroundItem(itemSeq: 12, row: 3, col: 3, itemType: 2, nowMs: 2_500L));
        Assert.Equal(2, board.RemoveGroundItemAt(3, 3, itemSeq: null));
        Assert.Equal(-1, board.ItemSeqAt(3, 3));
        // 3) 同一 itemSeq 加到不同格时应移动而非生成两份
        Assert.True(board.AddGroundItem(itemSeq: 20, row: 1, col: 1, itemType: 1, nowMs: 3_000L));
        Assert.True(board.AddGroundItem(itemSeq: 20, row: 5, col: 5, itemType: 1, nowMs: 4_000L));
        Assert.Equal(-1, board.ItemSeqAt(1, 1));
        Assert.Equal(20, board.ItemSeqAt(5, 5));
        Assert.Equal(1, board.ActiveItemCount);
        // 4) 对齐 sub_4716A5: 格上已有 itemType=139 时拒绝覆盖，且不移动原格中的其他 itemSeq
        Assert.True(board.AddGroundItem(itemSeq: 30, row: 2, col: 2, itemType: SimBoard.UnoverridableItemType, nowMs: 5_000L));
        Assert.False(board.AddGroundItem(itemSeq: 20, row: 2, col: 2, itemType: 1, nowMs: 6_000L));
        Assert.Equal(30, board.ItemSeqAt(2, 2));
        Assert.Equal(SimBoard.UnoverridableItemType, board.ItemTypeAt(2, 2));
        Assert.Equal(20, board.ItemSeqAt(5, 5));
        // 5) 推可移动箱覆盖目标格时同步销毁该格地面道具
        Assert.True(board.AddGroundItem(itemSeq: 40, row: 4, col: 3, itemType: 0, nowMs: 7_000L));
        board.OnBoxMoved(fromRow: 4, fromCol: 2, toRow: 4, toCol: 3);
        Assert.Equal(-1, board.ItemSeqAt(4, 3));
        Assert.Equal(-2, board.RemoveGroundItemBySeq(40));
    }

    // 原测试：BattleSimulation terrain mutations invalidate cached danger map
    [Fact]
    public void BattleSimulationTerrainMutationsInvalidateCachedDangerMap() {
        var grid = Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        it[3 * 7 + 3] = new InitialCellTile(TileKind.Box, Durability: 1);
            });
        var sim = new BattleSimulation(width: 7, height: 7);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: 0, spawnPosY: 39) }
                );
        sim.RegisterBomb(bombId: 1, ownerSlotId: 0, row: 3, col: 2, power: 3, fuseMs: 1_000L);
        // 箱子 (3,3) 阻挡水柱，(3,4) 最初安全
        var view = sim.ObservationView(0);
        Assert.Equal(SimBoard.DangerSafe, view.DangerAt(3, 4));
        // 外部炸毁 (3,3) 后，危险图缓存必须自动失效，(3,4) 立即变为 1000ms 危险
        sim.OnBoxDestroyed(3, 3);
        Assert.Equal(1_000, view.DangerAt(3, 4));
    }

    // 原测试：flameRemainingMsAt and tileHpAt track exact flame decay boundary and multi-hit durability
    [Fact]
    public void FlameRemainingMsAtAndTileHpAtTrackExactFlameDecayBoundaryAndMultiHitDurability() {
        var board = BuildBoard(setup: g => {
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Box, Durability: 2);
        g[3 * 7 + 2] = new InitialCellTile(TileKind.Wall);
            });
        Assert.Equal(2, board.TileHpAt(3, 4));
        Assert.Equal(0, board.TileHpAt(3, 2));
        Assert.Equal(0, board.TileHpAt(3, 3));
        Assert.Equal(0, board.TileHpAt(-1, 0));
        Assert.Equal(0, board.FlameRemainingMsAt(3, 3, nowMs: 1_000L));
        // t=1000 引爆，默认 flameWindowMs=570 -> expireAt=1570
        board.ExplodeAt(centerRow: 3, centerCol: 3, power: 2, nowMs: 1_000L);
        // 火焰剩余时间与 isCellOnFlame 严格等价
        Assert.Equal(570, board.FlameRemainingMsAt(3, 3, nowMs: 1_000L));
        Assert.Equal(270, board.FlameRemainingMsAt(3, 3, nowMs: 1_300L));
        Assert.Equal(1, board.FlameRemainingMsAt(3, 3, nowMs: 1_569L));
        Assert.True(board.IsCellOnFlame(3, 3, nowMs: 1_570L));
        Assert.Equal(1, board.FlameRemainingMsAt(3, 3, nowMs: 1_570L));
        Assert.False(board.IsCellOnFlame(3, 3, nowMs: 1_571L));
        Assert.Equal(0, board.FlameRemainingMsAt(3, 3, nowMs: 1_571L));
        Assert.Equal(0, board.FlameRemainingMsAt(-1, 0, nowMs: 1_000L));
        // 多耐久箱第一次命中血量 2 -> 1，仍不可通行；第二次命中血量 1 -> 0 且清为空地
        Assert.Equal(1, board.TileHpAt(3, 4));
        Assert.Equal(TileKind.Box, board.TileKindAt(3, 4));
        board.ExplodeAt(centerRow: 3, centerCol: 3, power: 2, nowMs: 2_000L);
        Assert.Equal(0, board.TileHpAt(3, 4));
        Assert.Equal(TileKind.Empty, board.TileKindAt(3, 4));
    }

    // 原测试：pin tile survives box destruction or push and supports ray lookup
    [Fact]
    public void PinTileSurvivesBoxDestructionOrPushAndSupportsRayLookup() {
        var board = BuildBoard(setup: g => {
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Box, Durability: 1, IsPinTile: true);
        g[3 * 7 + 5] = new InitialCellTile(TileKind.Empty, IsPinTile: true);
        g[2 * 7 + 4] = new InitialCellTile(TileKind.MovableBox, Durability: 1);
            });
        Assert.True(board.IsPinTileAt(3, 4));
        Assert.True(board.IsPinTileAt(3, 5));
        Assert.False(board.IsPinTileAt(3, 3));
        // 炸毁 (3,4) 上的箱子后，钉子属性必须依然保留
        board.ExplodeAt(centerRow: 3, centerCol: 3, power: 1, nowMs: 1_000L);
        Assert.Equal(TileKind.Empty, board.TileKindAt(3, 4));
        Assert.True(board.IsPinTileAt(3, 4));
        // 推箱进出 (3,4) 也不得抹除钉子
        board.OnBoxMoved(fromRow: 2, fromCol: 4, toRow: 3, toCol: 4);
        Assert.Equal(TileKind.MovableBox, board.TileKindAt(3, 4));
        Assert.True(board.IsPinTileAt(3, 4));
        // 射线查找第一颗钉子格
        var hit = board.FindFirstPinTileOnRay(fromRow: 3, fromCol: 1, toRow: 3, toCol: 6);
        Assert.True(hit >= 0);
        Assert.Equal(3, hit >>> 16);
        Assert.Equal(4, hit & 0xFFFF);
        Assert.Equal(-1, board.FindFirstPinTileOnRay(fromRow: 1, fromCol: 1, toRow: 1, toCol: 6));
        Assert.Equal(-1, board.FindFirstPinTileOnRay(fromRow: 0, fromCol: 0, toRow: 3, toCol: 5));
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
