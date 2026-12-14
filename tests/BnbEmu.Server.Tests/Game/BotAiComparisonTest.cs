// 移植自 BnbEmu test/kotlin/bnbemu/bot/BotAiComparisonTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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

public sealed class BotAiComparisonTest {
    private (int, int) Px(int row, int col) => ((col * 40), (row * 40 + 39));

    // 原测试：BotBrainRegistry registers basic and tactical brains
    [Fact]
    public void BotBrainRegistryRegistersBasicAndTacticalBrains() {
        Assert.True(BotBrainRegistry.Exists("basic"));
        Assert.True(BotBrainRegistry.Exists("tactical"));
        Assert.Equal("basic", BotBrainRegistry.Create("basic").Id);
        Assert.Equal("tactical", BotBrainRegistry.Create("tactical").Id);
    }

    // 原测试：BotSpaceTimeGrid models chain detonation, flame decay, multi-hit box and hypothetical bomb
    [Fact]
    public void BotSpaceTimeGridModelsChainDetonationFlameDecayMultiHitBoxAndHypotheticalBomb() {
        var grid = Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        it[3 * 7 + 4] = new InitialCellTile(TileKind.Box, Durability: 2);
            });
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(bombFuseMs: 2_800L, flameWindowMs: 600L));
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(0, 0).Item1, spawnPosY: Px(0, 0).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(6, 6).Item1, spawnPosY: Px(6, 6).Item2) },
                    startNowMs: 1_000L
                );
        // 泡 A @ (3,1) 500ms, 威力 2 -> 连锁 (3,3)；泡 B @ (3,3) 2400ms, 威力 2 -> 命中 (3,4) 2HP 箱子一次
        sim.RegisterBomb(bombId: 1, ownerSlotId: 0, row: 3, col: 1, power: 2, fuseMs: 500L);
        sim.RegisterBomb(bombId: 2, ownerSlotId: 0, row: 3, col: 3, power: 2, fuseMs: 2_400L);
        // 已有火焰 @ (0,5) 剩余 400ms
        sim.ExplodeAt(centerRow: 0, centerCol: 5, power: 1);
        sim.SyncClock(1_200L);
        var st = new BotSpaceTimeGrid();
        Assert.True(st.Build(sim.ObservationView(0)));
        // (0,5) 火焰剩余 400ms -> 0..399ms 危险，500..700ms 安全
        var flameCell = st.CellIndex(0, 5);
        Assert.True(st.IsUnsafeMsRange(flameCell, 0, 300));
        Assert.False(st.IsUnsafeMsRange(flameCell, 500, 700));
        // 泡 B 被泡 A 连锁提前到 300ms（1000+500-1200=300）引爆，火焰窗 600ms -> [300, 900) 危险，[1000, 1500] 安全
        var boxCell = st.CellIndex(3, 4);
        Assert.True(st.IsUnsafeMsRange(boxCell, 300, 800));
        Assert.False(st.IsUnsafeMsRange(boxCell, 1_000, 1_500));
        // 2HP 箱只挨了 1 炸，尚未摧毁
        Assert.Equal(BotSpaceTimeGrid.InfTime, st.BoxDestroyMs[boxCell]);
        // 追加一颗假想泡 @ (2,4) 威力 1、引信 1000ms -> 第二次命中 (3,4) 在 1000ms 摧毁 2HP 箱！
        Assert.True(st.Build(
                        obs: sim.ObservationView(0),
                        extraCell1: st.CellIndex(2, 4),
                        extraPower1: 1,
                        extraFuseMs1: 1_000,
                        extraOwner1: 0
                    ));
        Assert.Equal(1_000, st.BoxDestroyMs[boxCell]);
    }

    // 原测试：BotSpaceTimeGrid blocks barbed wire for movement but flame still crosses it
    [Fact]
    public void BotSpaceTimeGridBlocksBarbedWireForMovementButFlameStillCrossesIt() {
        var grid = Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        it[3 * 7 + 4] = new InitialCellTile(TileKind.BarbedWire);
            });
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(bombFuseMs: 2_800L, flameWindowMs: 570L));
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 3).Item1, spawnPosY: Px(3, 3).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(0, 0).Item1, spawnPosY: Px(0, 0).Item2) },
                    startNowMs: 1_000L
                );
        sim.RegisterBomb(bombId: 1, ownerSlotId: 0, row: 3, col: 3, power: 3, fuseMs: 500L);
        var st = new BotSpaceTimeGrid();
        Assert.True(st.Build(sim.ObservationView(0)));
        var wireCell = st.CellIndex(3, 4);
        Assert.Equal(BotSpaceTimeGrid.TerrainBarbedWire, st.Terrain[wireCell]);
        Assert.False(st.IsPassableAt(wireCell, 0, canPassBox: false, avoidObstacles: false), "铁丝网必须挡人");
        Assert.False(st.IsPassableAt(wireCell, 0, canPassBox: true, avoidObstacles: false), "穿箱载具也不能过铁丝网");
        // 水柱穿过铁丝网：铁丝网格与 (3,5) 都在 500ms 引爆时被波及
        Assert.True(st.IsUnsafeMsRange(wireCell, 500, 600));
        Assert.True(st.IsUnsafeMsRange(st.CellIndex(3, 5), 500, 600));
        // 铁丝网格不能放泡
        Assert.Equal(0, st.CountNewBoxesHitAt(wireCell, 3));
    }

    // 原测试：both Basic and Tactical escape imminent chain bombs without getting trapped
    [Fact]
    public void BothBasicAndTacticalEscapeImminentChainBombsWithoutGettingTrapped() {
        IReadOnlyList<Func<BotBrain>> brains = new Func<BotBrain>[] { () => new BasicBotBrain(), () => new TacticalBotBrain() };
        foreach (var factory in brains) {
            var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(bombFuseMs: 2_800L, flameWindowMs: 570L));
            sim.Reset(
                            initialTiles: Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray(),
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 3).Item1, spawnPosY: Px(3, 3).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(0, 0).Item1, spawnPosY: Px(0, 0).Item2) }
                        );
            // 在 (3,2) 和 (2,3) 放两颗即将引爆的泡，逼迫站在 (3,3) 的 Bot 必须沿安全路线逃离
            sim.RegisterBomb(bombId: 1, ownerSlotId: 1, row: 3, col: 2, power: 3, fuseMs: 900L);
            sim.RegisterBomb(bombId: 2, ownerSlotId: 1, row: 2, col: 3, power: 3, fuseMs: 1_100L);
            var brain = factory().Also(it => it.Reset());
            for (var repeatIndex = 0; repeatIndex < 60; repeatIndex++) {
                var intent = brain.DecideBattle(sim.ObservationView(0));
                sim.SetIntent(0, intent);
                sim.Step(33L);
            }
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{brain.Id} 应成功逃离危险水柱");
        }
    }

    // 原测试：Tactical rescues trapped ally promptly
    [Fact]
    public void TacticalRescuesTrappedAllyPromptly() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(trappedTimeoutMs: 5_000L));
        sim.Reset(
                    initialTiles: Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 1).Item1, spawnPosY: Px(3, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 0, spawnPosX: Px(3, 4).Item1, spawnPosY: Px(3, 4).Item2), new SimSlotSpec(slotId: 2, teamId: 1, spawnPosX: Px(0, 6).Item1, spawnPosY: Px(0, 6).Item2) }
                );
        Assert.True(sim.TrapActor(1));
        var brain = new TacticalBotBrain().Also(it => it.Reset());
        for (var repeatIndex = 0; repeatIndex < 60; repeatIndex++) {
            if (!sim.Slots[1].IsTrapped) continue;
            sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
            sim.Step(33L);
        }
        Assert.False(sim.Slots[1].IsTrapped, "TacticalBotBrain 应在安全前提下迅速营救受困队友");
    }

    // 原测试：Tactical avoids ground obstacles while pursuing target
    [Fact]
    public void TacticalAvoidsGroundObstaclesWhilePursuingTarget() {
        var grid = Enumerable.Range(0, 7 * 7).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        // 造一条横走廊：第 2 行和第 4 行在 col=2,3 放墙，但在 (3,3) 放地雷，上方 (1,3) 留绕行通道
        it[2 * 7 + 3] = new InitialCellTile(TileKind.Wall);
        it[4 * 7 + 3] = new InitialCellTile(TileKind.Wall);
            });
        var sim = new BattleSimulation(width: 7, height: 7);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 1).Item1, spawnPosY: Px(3, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: Px(3, 5).Item1, spawnPosY: Px(3, 5).Item2) }
                );
        sim.Board.SetObstacle(row: 3, col: 3, obstacleType: 1);
        var brain = new TacticalBotBrain().Also(it => it.Reset());
        for (var repeatIndex = 0; repeatIndex < 45; repeatIndex++) {
            sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
            sim.Step(33L);
        }
        Assert.Equal(1, sim.Board.ObstacleTypeAt(3, 3));
    }

    private (int, int) RunOscillationScan(IReadOnlyList<string> maps, IEnumerable<int> seeds, int maxTicks) {
        bool IsOpposite(BotMoveDirection a, BotMoveDirection b) => (a == BotMoveDirection.Left && b == BotMoveDirection.Right) ||
                        (a == BotMoveDirection.Right && b == BotMoveDirection.Left) ||
                        (a == BotMoveDirection.Up && b == BotMoveDirection.Down) ||
                        (a == BotMoveDirection.Down && b == BotMoveDirection.Up);
        var safeBoundaryEpisodes = 0;
        var totalOscEpisodes = 0;
        foreach (var mapName in maps) {
            var tpl = MapCatalog.ByName[mapName];
            var mapId = MapCatalog.RefByName(mapName)?.MapId ?? 0;
            foreach (var seed in seeds) {
                var sim = new BattleSimulation(width: tpl.Width, height: tpl.Height, mapId: mapId, config: new SimConfig(matchTimeoutMs: 60_000L, gameOverDelayMs: 0L));
                sim.ResetFromMapTemplate(
                                    template: tpl,
                                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, bomberId: 0), new SimSlotSpec(slotId: 1, teamId: 1, bomberId: 0) },
                                    randomSeed: seed
                                );
                var brains = new[] { new TacticalBotBrain().Also(it => it.Reset()), new TacticalBotBrain().Also(it => it.Reset()) };
                var dirs = Enumerable.Range(0, 2).Select(it => new List<BotMoveDirection>(maxTicks)).ToArray();
                var dangers = Enumerable.Range(0, 2).Select(it => new List<int>(maxTicks)).ToArray();
                for (int tick = 0, tickLimit = maxTicks; tick < tickLimit; tick++) {
                    for (int s = 0, sLimit = 1; s <= sLimit; s++) {
                        var slot = sim.Slots[s];
                        if (!slot.IsAlive || slot.IsTrapped) continue;
                        var view = sim.ObservationView(s);
                        var intent = brains[s].DecideBattle(view);
                        sim.SetIntent(s, intent);
                        dirs[s].Add(intent.Move);
                        dangers[s].Add(view.DangerAt(slot.GridRow, slot.GridCol));
                    }
                    sim.Step(33L);
                    if (sim.IsFinished) break;
                }
                for (int s = 0, sLimit = 1; s <= sLimit; s++) {
                    var d = dirs[s];
                    var run = 0;
                    var i = 1;
                    while (i <= d.Count) {
                        if (i < d.Count && IsOpposite(d[i - 1], d[i])) {
                            run++;
                        } else {
                            if (run >= 4) {
                                totalOscEpisodes++;
                                var slice = (Enumerable.Range(i - run - 1, (i) - (i - run - 1))).Select(it => dangers[s][it]).ToList();
                                if (slice.Any(it => it < 0)) safeBoundaryEpisodes++;
                            }
                            run = 0;
                        }
                        i++;
                    }
                }
            }
        }
        return (safeBoundaryEpisodes, totalOscEpisodes);
    }

    // 原测试：Tactical avoids post-bomb safe-zone high-frequency direction oscillation
    [Fact]
    public void TacticalAvoidsPostBombSafeZoneHighFrequencyDirectionOscillation() {
        var (safeBoundaryEpisodes, totalOscEpisodes) = RunOscillationScan(
                    maps: new[] { "Village10" },
                    seeds: Enumerable.Range(1, (2) - (1) + 1),
                    maxTicks: 600
                );
        Assert.Equal(0, safeBoundaryEpisodes);
        Assert.True(totalOscEpisodes <= 1, $"TacticalBotBrain 冒烟回归高频反向抽搐应极低: {totalOscEpisodes}");
    }

    // 原测试：Tactical avoids post-bomb safe-zone oscillation across classic maps
    // 原版 @Tag("slow")，pom excludedGroups 默认排除；此处以 Trait 对应，默认跑测排除。
    [Fact]
    [Trait("Category", "slow")]
    public void TacticalAvoidsPostBombSafeZoneOscillationAcrossClassicMaps() {
        var (safeBoundaryEpisodes, totalOscEpisodes) = RunOscillationScan(
                    maps: new[] { "Village10", "Bula00", "Cemetery04" },
                    seeds: Enumerable.Range(1, (10) - (1) + 1),
                    maxTicks: 900
                );
        Assert.Equal(0, safeBoundaryEpisodes);
        Assert.True(totalOscEpisodes <= 2, $"TacticalBotBrain 高频反向抽搐总数应维持极低水平: {totalOscEpisodes}");
    }

    // 原测试：Basic and Tactical break out of known deadlock spawns and 2HP StrongBox pockets
    [Fact]
    public void BasicAndTacticalBreakOutOfKnownDeadlockSpawnsAnd2HPStrongBoxPockets() {
        // 局部类型 SpawnCase 已提升为嵌套类（见类尾）
        var cases = new[] { new SpawnCase("Village10", 1, 13, 11, 1), new SpawnCase("Village10", 11, 1, 1, 13), new SpawnCase("Village10", 0, 0, 12, 14), new SpawnCase("Camp04", 2, 1, 10, 13), new SpawnCase("Cemetery01", 6, 4, 6, 10), new SpawnCase("Bula20", 7, 13, 0, 6), new SpawnCase("Camp13", 6, 9, 2, 2) };
        IReadOnlyList<Func<BotBrain>> brains = new Func<BotBrain>[] { () => new BasicBotBrain(), () => new TacticalBotBrain() };
        foreach (var c in cases) {
            var tpl = MapCatalog.ByName[c.MapName];
            foreach (var factory in brains) {
                var sim = new BattleSimulation(width: tpl.Width, height: tpl.Height, config: new SimConfig(matchTimeoutMs: 30_000L));
                sim.Reset(
                                    initialTiles: tpl.InitialTiles.ToArray(),
                                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(c.Row, c.Col).Item1, spawnPosY: Px(c.Row, c.Col).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(c.EnemyRow, c.EnemyCol).Item1, spawnPosY: Px(c.EnemyRow, c.EnemyCol).Item2) }
                                );
                var brain = factory().Also(it => it.Reset());
                var movedTicks = 0;
                var bombsPlaced = 0;
                var boxesBroken = 0;
                var sink = new TestBattleEventSink { OnBombPlaced = (slotId, bombId, row, col, power) => {
                if (slotId == 0) bombsPlaced++;
                }, OnBoxDestroyed = (row, col, revealedItemSeq, revealedItemType, ownerSlotId) => {
                if (ownerSlotId == 0) boxesBroken++;
                } };
                for (var repeatIndex = 0; repeatIndex < 450; repeatIndex++) {
                    // ~15s
                    var intent = brain.DecideBattle(sim.ObservationView(0));
                    if (intent.Move != BotMoveDirection.None) movedTicks++;
                    sim.SetIntent(0, intent);
                    sim.Step(33L, sink);
                }
                Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{brain.Id} @ {c.MapName}({c.Row},{c.Col}) 不应自杀");
                Assert.True(movedTicks >= 40, $"{brain.Id} @ {c.MapName}({c.Row},{c.Col}) 应持续移动而非站桩 (movedTicks={movedTicks})");
                Assert.True(bombsPlaced >= 2 && boxesBroken >= 2, $"{brain.Id} @ {c.MapName}({c.Row},{c.Col}) 应持续破箱开路 (bombs={bombsPlaced}, boxes={boxesBroken})");
            }
        }
        // 2HP 多耐久箱封路验证：单泡仅扣血 1 点时也应持续放泡凿开
        foreach (var factory in brains) {
            var grid = Enumerable.Range(0, 7 * 7).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
            it[1 * 7 + 1] = InitialCellTile.Empty;
            it[1 * 7 + 2] = InitialCellTile.Empty;
            it[2 * 7 + 1] = InitialCellTile.Empty;
            it[1 * 7 + 3] = new InitialCellTile(TileKind.Box, Durability: 2);
            it[1 * 7 + 4] = InitialCellTile.Empty;
            it[1 * 7 + 5] = InitialCellTile.Empty;
                });
            var sim = new BattleSimulation(width: 7, height: 7);
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(1, 1).Item1, spawnPosY: Px(1, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(1, 5).Item1, spawnPosY: Px(1, 5).Item2) }
                        );
            var brain = factory().Also(it => it.Reset());
            for (var repeatIndex = 0; repeatIndex < 300; repeatIndex++) {
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(33L);
            }
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{brain.Id} 凿开 2HP 箱不应自杀");
            Assert.True(sim.Board.IsWalkable(1, 3), $"{brain.Id} 应连续放泡凿开 2HP 封路箱");
        }
    }

    // 原测试：full standard 15x13 map spawn scan verifies deadlock elimination for Basic and Tactical
    // 原版 @Tag("slow")，pom excludedGroups 默认排除；此处以 Trait 对应，默认跑测排除。
    [Fact]
    [Trait("Category", "slow")]
    public void FullStandard15x13MapSpawnScanVerifiesDeadlockEliminationForBasicAndTactical() {
        var standardMaps = MapCatalog.All.Where(it => it.Width == 15 && it.Height == 13 && it.MonsterStage == null && it.Spawns.Count >= 2).ToList();
        // 局部类型 SpawnTask 已提升为嵌套类（见类尾）
        var tasks = new List<SpawnTask>(4_000);
        foreach (var tplValue in standardMaps) {
            for (int si = 0, siLimit = tplValue.Spawns.Count; si < siLimit; si++) {
                var sp = tplValue.Spawns[si];
                var enemySp = tplValue.Spawns[(si + 1) % tplValue.Spawns.Count];
                if (sp != enemySp) tasks.Add(new SpawnTask(tplValue, si));
            }
        }
        // 精确检查出生点连通分量是否物理可玩（可直达敌人，或存在至少一个 1 威力炸箱且能逃出十字水柱的空地；
        // 排除纯靠推箱子出笼的 1~3 格 MOVABLE_BOX 锁闭位与全固墙无箱 Bonus 图）
        bool IsPhysicallyPlayable(MapTemplate tpl, int sr, int sc, int er, int ec) {
            var w = tpl.Width;
            var h = tpl.Height;
            var tiles = tpl.InitialTiles;
            var visited = new bool[w * h];
            var q = new int[w * h];
            var head = 0;
            var tail = 0;
            var start = sr * w + sc;
            visited[start] = true;
            q[tail++] = start;
            var dr = new[] { 0, -1, 0, 1 };
            var dc = new[] { -1, 0, 1, 0 };
            while (head < tail) {
                var cur = q[head++];
                var r = cur / w;
                var c = cur % w;
                if (r == er && c == ec) return true;
                for (int d = 0, dLimit = 4; d < dLimit; d++) {
                    var nr = r + dr[d];
                    var nc = c + dc[d];
                    if (!(nr >= 0 && nr < h)|| !(nc >= 0 && nc < w)) continue;
                    var nIdx = nr * w + nc;
                    if (!visited[nIdx] && tiles[nIdx].Walkable) {
                        visited[nIdx] = true;
                        q[tail++] = nIdx;
                    }
                }
            }
            // 检查连通分量内是否存在任意格 u：相邻至少 1 个可炸箱，且存在某个可达格 v 不在 u 的 1 威力十字水柱内
            for (int i = 0, iLimit = tail; i < iLimit; i++) {
                var u = q[i];
                var ur = u / w;
                var uc = u % w;
                var hitsBox = false;
                for (int d = 0, dLimit = 4; d < dLimit; d++) {
                    var nr = ur + dr[d];
                    var nc = uc + dc[d];
                    if ((nr >= 0 && nr < h)&& (nc >= 0 && nc < w)&& tiles[nr * w + nc].Destructible) {
                        hitsBox = true;
                        break;
                    }
                }
                if (!hitsBox) continue;
                for (int j = 0, jLimit = tail; j < jLimit; j++) {
                    var v = q[j];
                    var vr = v / w;
                    var vc = v % w;
                    var inCross = (vr == ur && Math.Abs(vc - uc) <= 1) ||
                                            (vc == uc && Math.Abs(vr - ur) <= 1);
                    if (!inCross) return true;
                }
            }
            return false;
        }
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            // 局部类型 ScanOutcome 已提升为嵌套类（见类尾）
            var outcomes = tasks.AsParallel().Select(task => {
            var tpl2 = task.Tpl;
            var sp = tpl2.Spawns[task.SpawnIdx];
            var enemySp = tpl2.Spawns[(task.SpawnIdx + 1) % tpl2.Spawns.Count];
            var playable2 = IsPhysicallyPlayable(tpl2, sp.Row, sp.Col, enemySp.Row, enemySp.Col);
            var sim = new BattleSimulation(width: tpl2.Width, height: tpl2.Height, config: new SimConfig(matchTimeoutMs: 30_000L));
            sim.Reset(
                                initialTiles: tpl2.InitialTiles.ToArray(),
                                slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: sp.ToBomberPixel().Item1, spawnPosY: sp.ToBomberPixel().Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: enemySp.ToBomberPixel().Item1, spawnPosY: enemySp.ToBomberPixel().Item2) }
                            );
            var brain = factory().Also(it => it.Reset());
            var movedTicks = 0;
            var bombs = 0;
            var lastMoveTick = -1;
            var trapped = false;
            var trappedTick = -1;
            var sink = new TestBattleEventSink { OnBombPlaced = (slotId, bombId, row, col, power) => {
            if (slotId == 0) bombs++;
            } };
            for (int t = 0, tLimit = 240; t < tLimit; t++) {
                var intent = brain.DecideBattle(sim.ObservationView(0));
                if (intent.Move != BotMoveDirection.None) {
                    movedTicks++;
                    lastMoveTick = t;
                }
                sim.SetIntent(0, intent);
                sim.Step(33L, sink);
                if (!sim.Slots[0].IsAlive || sim.Slots[0].IsTrapped) {
                    trapped = true;
                    trappedTick = t;
                    break;
                }
            }
            var distToEnemy = Math.Abs(sim.Slots[0].GridRow - enemySp.Row) + Math.Abs(sim.Slots[0].GridCol - enemySp.Col);
            var stall = movedTicks > 0 && bombs <= 1 && lastMoveTick < 120 && !trapped && distToEnemy > 2;
            var lbl = ((trapped ? $"{tpl2.Name}({sp.Row},{sp.Col})@t={trappedTick}" : (movedTicks == 0 ? $"{tpl2.Name}({sp.Row},{sp.Col})" : (stall ? $"{tpl2.Name}({sp.Row},{sp.Col})[b={bombs},m={movedTicks},last={lastMoveTick}]" : ""))));
            return new ScanOutcome(playable2, movedTicks == 0, stall, trapped, lbl);
                }).ToList().ToList();
            var total = outcomes.Count;
            var playableTotal = outcomes.Count(it => it.Playable);
            var zeroAll = outcomes.Count(it => it.ZeroMove);
            var zeroPlayable = outcomes.Where(it => it.Playable && it.ZeroMove).ToList();
            var stallPlayable = outcomes.Where(it => it.Playable && it.EarlyStall).ToList();
            var trappedAll = outcomes.Where(it => it.SelfTrapped).ToList();
            Console.WriteLine($"[SpawnScan {name}] total={total} (playable={playableTotal}) | " +
                                $"zeroMove={zeroAll} (playable={zeroPlayable.Count}) | " +
                                $"earlyStall(playable)={stallPlayable.Count} | " +
                                $"selfTrapped={trappedAll.Count} | " +
                                $"zeroSamples={zeroPlayable.Take(10).ToList().Select(it => it.Label).ToList()} | " +
                                $"stallSamples={stallPlayable.Take(10).ToList().Select(it => it.Label).ToList()} | " +
                                $"trapSamples={trappedAll.Take(10).ToList().Select(it => it.Label).ToList()}");
            Assert.Empty(trappedAll);
            Assert.Empty(zeroPlayable);
            Assert.Empty(stallPlayable);
        }
    }

    // 原测试：headless smoke benchmark verifies Basic and Tactical vs Dummy on Village10
    [Fact]
    public void HeadlessSmokeBenchmarkVerifiesBasicAndTacticalVsDummyOnVillage10() {
        var maps = new[] { "Village10" };
        var cfg = new SimConfig(matchTimeoutMs: 45_000L, gameOverDelayMs: 0L);
        var basicVsDummy = RunSymmetric1v1("Basic", () => new BasicBotBrain(), "Dummy", () => new DummyBotBrain(), maps, pairsPerMap: 1, cfg: cfg, maxTicks: 1_200);
        Assert.Equal(2, basicVsDummy.Total);
        Assert.True(basicVsDummy.AWins >= basicVsDummy.BWins, $"Basic 冒烟局不应劣于 Dummy: {basicVsDummy.Format()}");
        var tacVsDummy = RunSymmetric1v1("Tactical", () => new TacticalBotBrain(), "Dummy", () => new DummyBotBrain(), maps, pairsPerMap: 1, cfg: cfg, maxTicks: 1_200);
        Assert.Equal(2, tacVsDummy.Total);
        Assert.True(tacVsDummy.AWins >= tacVsDummy.BWins, $"Tactical 冒烟局不应劣于 Dummy: {tacVsDummy.Format()}");
    }

    // 原测试：headless symmetric benchmark compares Dummy, Basic and Tactical across classic maps
    // 原版 @Tag("slow")，pom excludedGroups 默认排除；此处以 Trait 对应，默认跑测排除。
    [Fact]
    [Trait("Category", "slow")]
    public void HeadlessSymmetricBenchmarkComparesDummyBasicAndTacticalAcrossClassicMaps() {
        var maps = new[] { "Village10", "Bula00", "Cemetery04" };
        var cfg = new SimConfig(matchTimeoutMs: 90_000L, gameOverDelayMs: 0L);
        // 1) Basic vs Dummy (3 maps × 8 symmetric games = 24 games)
        var basicVsDummy = RunSymmetric1v1("Basic", () => new BasicBotBrain(), "Dummy", () => new DummyBotBrain(), maps, pairsPerMap: 4, cfg: cfg);
        Console.WriteLine(basicVsDummy.Format());
        Assert.True(basicVsDummy.AWins > basicVsDummy.BWins, $"Basic 应对 Dummy 取得明显优势: {basicVsDummy.Format()}");
        // 2) Tactical vs Dummy (3 maps × 8 symmetric games = 24 games)
        var tacVsDummy = RunSymmetric1v1("Tactical", () => new TacticalBotBrain(), "Dummy", () => new DummyBotBrain(), maps, pairsPerMap: 4, cfg: cfg);
        Console.WriteLine(tacVsDummy.Format());
        Assert.True(tacVsDummy.AWins > tacVsDummy.BWins, $"Tactical 应对 Dummy 取得明显优势: {tacVsDummy.Format()}");
        // 3) Tactical vs Basic 1v1 (3 maps × 20 symmetric games = 60 games)
        var tacVsBasic1v1 = RunSymmetric1v1("Tactical", () => new TacticalBotBrain(), "Basic", () => new BasicBotBrain(), maps, pairsPerMap: 10, cfg: cfg);
        Console.WriteLine(tacVsBasic1v1.Format());
        // 4) Tactical vs Basic 2v2 (3 maps × 12 symmetric games = 36 games)
        var tacVsBasic2v2 = RunSymmetric2v2("Tactical", () => new TacticalBotBrain(), "Basic", () => new BasicBotBrain(), maps, pairsPerMap: 6, cfg: cfg);
        Console.WriteLine(tacVsBasic2v2.Format());
        Assert.True(tacVsBasic1v1.AWins + tacVsBasic2v2.AWins >= tacVsBasic1v1.BWins + tacVsBasic2v2.BWins, $"Tactical 在 1v1+2v2 综合对抗中应不弱于 Basic: 1v1={tacVsBasic1v1.Format()} | 2v2={tacVsBasic2v2.Format()}");
    }

    private sealed class MatchupReport {
        public string Label { get; }

        public int Total { get; }

        public int AWins { get; }

        public int BWins { get; }

        public int Draws { get; }

        public int AKills { get; }

        public int BKills { get; }

        public int ABoxes { get; }

        public int BBoxes { get; }

        public int AItems { get; }

        public int BItems { get; }

        public long WallTimeMs { get; }

        public double TicksPerSec { get; }

        public MatchupReport(string label, int total, int aWins, int bWins, int draws, int aKills, int bKills, int aBoxes, int bBoxes, int aItems, int bItems, long wallTimeMs, double ticksPerSec) {
            Label = label;
            Total = total;
            AWins = aWins;
            BWins = bWins;
            Draws = draws;
            AKills = aKills;
            BKills = bKills;
            ABoxes = aBoxes;
            BBoxes = bBoxes;
            AItems = aItems;
            BItems = bItems;
            WallTimeMs = wallTimeMs;
            TicksPerSec = ticksPerSec;
        }

        public string Format() {
            var decided = Math.Max((AWins + BWins), 1);
            var aRate = AWins * 100.0 / Math.Max(Total, 1);
            var aDecidedRate = AWins * 100.0 / decided;
            return $"[{Label}] total={Total} | A={AWins} B={BWins} Draw={Draws} " +
                            $"(A win={string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1}", aRate)}%, non-draw={string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1}", aDecidedRate)}%) | " +
                            $"kills(A={AKills},B={BKills}) boxes(A={ABoxes},B={BBoxes}) items(A={AItems},B={BItems}) | " +
                            $"{WallTimeMs}ms ({string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F0}", TicksPerSec)} ticks/s)";
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public MatchupReport Copy(string? label = null, int? total = null, int? aWins = null, int? bWins = null, int? draws = null, int? aKills = null, int? bKills = null, int? aBoxes = null, int? bBoxes = null, int? aItems = null, int? bItems = null, long? wallTimeMs = null, double? ticksPerSec = null) => new MatchupReport(label: label ?? Label, total: total ?? Total, aWins: aWins ?? AWins, bWins: bWins ?? BWins, draws: draws ?? Draws, aKills: aKills ?? AKills, bKills: bKills ?? BKills, aBoxes: aBoxes ?? ABoxes, bBoxes: bBoxes ?? BBoxes, aItems: aItems ?? AItems, bItems: bItems ?? BItems, wallTimeMs: wallTimeMs ?? WallTimeMs, ticksPerSec: ticksPerSec ?? TicksPerSec);

        public override bool Equals(object? obj) => obj is MatchupReport other && EqualityComparer<string>.Default.Equals(Label, other.Label) && EqualityComparer<int>.Default.Equals(Total, other.Total) && EqualityComparer<int>.Default.Equals(AWins, other.AWins) && EqualityComparer<int>.Default.Equals(BWins, other.BWins) && EqualityComparer<int>.Default.Equals(Draws, other.Draws) && EqualityComparer<int>.Default.Equals(AKills, other.AKills) && EqualityComparer<int>.Default.Equals(BKills, other.BKills) && EqualityComparer<int>.Default.Equals(ABoxes, other.ABoxes) && EqualityComparer<int>.Default.Equals(BBoxes, other.BBoxes) && EqualityComparer<int>.Default.Equals(AItems, other.AItems) && EqualityComparer<int>.Default.Equals(BItems, other.BItems) && EqualityComparer<long>.Default.Equals(WallTimeMs, other.WallTimeMs) && EqualityComparer<double>.Default.Equals(TicksPerSec, other.TicksPerSec);

        public override int GetHashCode() {
                var hash = new HashCode();
                hash.Add(Label);
                hash.Add(Total);
                hash.Add(AWins);
                hash.Add(BWins);
                hash.Add(Draws);
                hash.Add(AKills);
                hash.Add(BKills);
                hash.Add(ABoxes);
                hash.Add(BBoxes);
                hash.Add(AItems);
                hash.Add(BItems);
                hash.Add(WallTimeMs);
                hash.Add(TicksPerSec);
                return hash.ToHashCode();
            }

        public override string ToString() => $"MatchupReport(label={Label}, total={Total}, aWins={AWins}, bWins={BWins}, draws={Draws}, aKills={AKills}, bKills={BKills}, aBoxes={ABoxes}, bBoxes={BBoxes}, aItems={AItems}, bItems={BItems}, wallTimeMs={WallTimeMs}, ticksPerSec={TicksPerSec})";
    }

    private MatchupReport RunSymmetric1v1(string nameA, Func<BotBrain> factoryA, string nameB, Func<BotBrain> factoryB, IReadOnlyList<string> maps, int pairsPerMap, SimConfig cfg, int maxTicks = 2_800) {
        var specs = new List<HeadlessMatchSpec>(maps.Count * pairsPerMap * 2);
        var aTeamByIdx = new int[maps.Count * pairsPerMap * 2];
        var idx = 0;
        foreach (var mapName in maps) {
            var refValue = MapCatalog.RefByName(mapName);
            var tpl = MapCatalog.ByName[mapName];
            for (int p = 0, pLimit = pairsPerMap; p < pLimit; p++) {
                var seed = 1000 + p * 37;
                // 正向: slot 0 = A (team 0), slot 1 = B (team 1)
                specs.Add(new HeadlessMatchSpec(template: tpl, mapId: refValue?.MapId ?? 0, slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: factoryA), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: factoryB) }, seed: seed, config: cfg, maxTicks: maxTicks));
                aTeamByIdx[idx++] = 0;
                // 反向换边: slot 0 = B (team 0), slot 1 = A (team 1)
                specs.Add(new HeadlessMatchSpec(template: tpl, mapId: refValue?.MapId ?? 0, slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: factoryB), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: factoryA) }, seed: seed, config: cfg, maxTicks: maxTicks));
                aTeamByIdx[idx++] = 1;
            }
        }
        return Summarize($"{nameA} vs {nameB} (1v1)", specs, aTeamByIdx);
    }

    private MatchupReport RunSymmetric2v2(string nameA, Func<BotBrain> factoryA, string nameB, Func<BotBrain> factoryB, IReadOnlyList<string> maps, int pairsPerMap, SimConfig cfg) {
        var specs = new List<HeadlessMatchSpec>(maps.Count * pairsPerMap * 2);
        var aTeamByIdx = new int[maps.Count * pairsPerMap * 2];
        var idx = 0;
        foreach (var mapName in maps) {
            var refValue = MapCatalog.RefByName(mapName);
            var tpl = MapCatalog.ByName[mapName];
            for (int p = 0, pLimit = pairsPerMap; p < pLimit; p++) {
                var seed = 5000 + p * 41;
                specs.Add(new HeadlessMatchSpec(template: tpl, mapId: refValue?.MapId ?? 0, slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: factoryA), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: factoryB), new HeadlessSlotConfig(slotId: 2, teamId: 0, brainFactory: factoryA), new HeadlessSlotConfig(slotId: 3, teamId: 1, brainFactory: factoryB) }, seed: seed, config: cfg, maxTicks: 2_800));
                aTeamByIdx[idx++] = 0;
                specs.Add(new HeadlessMatchSpec(template: tpl, mapId: refValue?.MapId ?? 0, slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: factoryB), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: factoryA), new HeadlessSlotConfig(slotId: 2, teamId: 0, brainFactory: factoryB), new HeadlessSlotConfig(slotId: 3, teamId: 1, brainFactory: factoryA) }, seed: seed, config: cfg, maxTicks: 2_800));
                aTeamByIdx[idx++] = 1;
            }
        }
        return Summarize($"{nameA} vs {nameB} (2v2)", specs, aTeamByIdx);
    }

    private MatchupReport Summarize(string label, IReadOnlyList<HeadlessMatchSpec> specs, int[] aTeamByIdx) {
        var batch = HeadlessMatchRunner.RunBatch(specs);
        var aWins = 0;
        var bWins = 0;
        var draws = 0;
        var aKills = 0;
        var bKills = 0;
        var aBoxes = 0;
        var bBoxes = 0;
        var aItems = 0;
        var bItems = 0;
        for (int i = 0, iLimit = batch.Results.Count; i < iLimit; i++) {
            var res = batch.Results[i];
            var aTeam = aTeamByIdx[i];
            var output = res.Outcome;
            if (output is SimMatchOutcome.TeamWin) {
                if (((SimMatchOutcome.TeamWin)output).TeamId == aTeam) aWins++; else bWins++;
            }
            else if (output == SimMatchOutcome.Draw) {
                draws++;
            }
            foreach (var m in res.SlotMetrics.Values) {
                if (m.TeamId == aTeam) {
                    aKills += m.Kills;
                    aBoxes += m.BoxesDestroyed;
                    aItems += m.ItemsPicked;
                } else {
                    bKills += m.Kills;
                    bBoxes += m.BoxesDestroyed;
                    bItems += m.ItemsPicked;
                }
            }
        }
        return new MatchupReport(label: label, total: batch.TotalMatches, aWins: aWins, bWins: bWins, draws: draws, aKills: aKills, bKills: bKills, aBoxes: aBoxes, bBoxes: bBoxes, aItems: aItems, bItems: bItems, wallTimeMs: batch.WallTimeMs, ticksPerSec: batch.TicksPerSec);
    }

    private sealed class SpawnCase {
        public string MapName { get; }

        public int Row { get; }

        public int Col { get; }

        public int EnemyRow { get; }

        public int EnemyCol { get; }

        public SpawnCase(string mapName, int row, int col, int enemyRow, int enemyCol) {
            MapName = mapName;
            Row = row;
            Col = col;
            EnemyRow = enemyRow;
            EnemyCol = enemyCol;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public SpawnCase Copy(string? mapName = null, int? row = null, int? col = null, int? enemyRow = null, int? enemyCol = null) => new SpawnCase(mapName: mapName ?? MapName, row: row ?? Row, col: col ?? Col, enemyRow: enemyRow ?? EnemyRow, enemyCol: enemyCol ?? EnemyCol);

        public override bool Equals(object? obj) => obj is SpawnCase other && EqualityComparer<string>.Default.Equals(MapName, other.MapName) && EqualityComparer<int>.Default.Equals(Row, other.Row) && EqualityComparer<int>.Default.Equals(Col, other.Col) && EqualityComparer<int>.Default.Equals(EnemyRow, other.EnemyRow) && EqualityComparer<int>.Default.Equals(EnemyCol, other.EnemyCol);

        public override int GetHashCode() => HashCode.Combine(MapName, Row, Col, EnemyRow, EnemyCol);

        public override string ToString() => $"SpawnCase(mapName={MapName}, row={Row}, col={Col}, enemyRow={EnemyRow}, enemyCol={EnemyCol})";
    }

    private sealed class SpawnTask {
        public MapTemplate Tpl { get; }

        public int SpawnIdx { get; }

        public SpawnTask(MapTemplate tpl, int spawnIdx) {
            Tpl = tpl;
            SpawnIdx = spawnIdx;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public SpawnTask Copy(MapTemplate? tpl = null, int? spawnIdx = null) => new SpawnTask(tpl: tpl ?? Tpl, spawnIdx: spawnIdx ?? SpawnIdx);

        public override bool Equals(object? obj) => obj is SpawnTask other && EqualityComparer<MapTemplate>.Default.Equals(Tpl, other.Tpl) && EqualityComparer<int>.Default.Equals(SpawnIdx, other.SpawnIdx);

        public override int GetHashCode() => HashCode.Combine(Tpl, SpawnIdx);

        public override string ToString() => $"SpawnTask(tpl={Tpl}, spawnIdx={SpawnIdx})";
    }

    private sealed class ScanOutcome {
        public bool Playable { get; }

        public bool ZeroMove { get; }

        public bool EarlyStall { get; }

        public bool SelfTrapped { get; }

        public string Label { get; }

        public ScanOutcome(bool playable, bool zeroMove, bool earlyStall, bool selfTrapped, string label) {
            Playable = playable;
            ZeroMove = zeroMove;
            EarlyStall = earlyStall;
            SelfTrapped = selfTrapped;
            Label = label;
        }

        // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
        public ScanOutcome Copy(bool? playable = null, bool? zeroMove = null, bool? earlyStall = null, bool? selfTrapped = null, string? label = null) => new ScanOutcome(playable: playable ?? Playable, zeroMove: zeroMove ?? ZeroMove, earlyStall: earlyStall ?? EarlyStall, selfTrapped: selfTrapped ?? SelfTrapped, label: label ?? Label);

        public override bool Equals(object? obj) => obj is ScanOutcome other && EqualityComparer<bool>.Default.Equals(Playable, other.Playable) && EqualityComparer<bool>.Default.Equals(ZeroMove, other.ZeroMove) && EqualityComparer<bool>.Default.Equals(EarlyStall, other.EarlyStall) && EqualityComparer<bool>.Default.Equals(SelfTrapped, other.SelfTrapped) && EqualityComparer<string>.Default.Equals(Label, other.Label);

        public override int GetHashCode() => HashCode.Combine(Playable, ZeroMove, EarlyStall, SelfTrapped, Label);

        public override string ToString() => $"ScanOutcome(playable={Playable}, zeroMove={ZeroMove}, earlyStall={EarlyStall}, selfTrapped={SelfTrapped}, label={Label})";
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
