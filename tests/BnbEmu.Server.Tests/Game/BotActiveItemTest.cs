// 移植自 BnbEmu test/kotlin/bnbemu/bot/BotActiveItemTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Headless;
using BnbEmu.Server.Game.Sim;
using BnbEmu.Server.Handlers.Battle;
using BnbEmu.Server.Packets.Battle;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

//
// 服务端 Bot 四大主动道具（飞镖 Dart、针 Needle、弹簧鞋 Spring、盾牌 Shield）完整回归测试：
// 覆盖属性表解析、单口袋覆盖规则、纯仿真物理状态机、AI 战术决策、Camp 铁丝网实战突破与在线协议字节级验证。
//
public sealed class BotActiveItemTest {
    private (int, int) Px(int row, int col) => ((col * 40), (row * 40 + 39));

    private int DartItemType => BattleAttrCatalog.FindItemType("Item/ItemDart");

    private int NeedleItemType => BattleAttrCatalog.FindItemType("Item/ItemNiddle");

    private int SpringItemType => BattleAttrCatalog.FindItemType("Spring");

    private int ShieldItemType => BattleAttrCatalog.FindItemType("Item/ItemShield");

    // 原测试：ItemAttr classifies Dart, Needle, Spring and Shield with exact pocket counts and shield durations
    [Fact]
    public void ItemAttrClassifiesDartNeedleSpringAndShieldWithExactPocketCountsAndShieldDurations() {
        var dart = BattleAttrCatalog.ItemSpec(DartItemType)!;
        Assert.Equal(BattleItemCategory.Dart, dart.Category);
        Assert.Equal(ActiveItemKind.Dart, dart.ActiveKind);
        Assert.Equal(3, dart.PocketCount);
        var needle = BattleAttrCatalog.ItemSpec(NeedleItemType)!;
        Assert.Equal(BattleItemCategory.Needle, needle.Category);
        Assert.Equal(ActiveItemKind.Needle, needle.ActiveKind);
        Assert.Equal(1, needle.PocketCount);
        var cpNeedle = BattleAttrCatalog.ItemSpec(BattleAttrCatalog.FindItemType("Item/ItemCpNiddle"))!;
        Assert.Equal(ActiveItemKind.Other, cpNeedle.ActiveKind);
        var spring = BattleAttrCatalog.ItemSpec(SpringItemType)!;
        Assert.Equal(BattleItemCategory.Spring, spring.Category);
        Assert.Equal(ActiveItemKind.Spring, spring.ActiveKind);
        Assert.Equal(3, spring.PocketCount);
        var shield = BattleAttrCatalog.ItemSpec(ShieldItemType)!;
        Assert.Equal(BattleItemCategory.Shield, shield.Category);
        Assert.Equal(ActiveItemKind.Shield, shield.ActiveKind);
        Assert.Equal(2, shield.PocketCount);
        Assert.Equal((2_000L, 1_000L), BattleAttrCatalog.ShieldDurationsMs(ShieldItemType));
    }

    // 原测试：single active item pocket overwrites previous item on pickup matching CA 0x46133A
    [Fact]
    public void SingleActiveItemPocketOverwritesPreviousItemOnPickupMatchingCA0x46133A() {
        var sim = new BattleSimulation(width: 7, height: 7);
        sim.Reset(
                    initialTiles: Enumerable.Range(0, 49).Select(it => InitialCellTile.Empty).ToArray(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 3).Item1, spawnPosY: Px(3, 3).Item2) }
                );
        var stats = sim.Slots[0].Stats;
        sim.ApplyItemToSlot(0, SpringItemType);
        Assert.Equal(ActiveItemKind.Spring, stats.ActiveItemKind);
        Assert.Equal(3, stats.ActiveItemCount);
        sim.ApplyItemToSlot(0, DartItemType);
        Assert.Equal(ActiveItemKind.Dart, stats.ActiveItemKind);
        Assert.Equal(3, stats.ActiveItemCount);
        Assert.Equal(0, stats.SpringCount);
        sim.ApplyItemToSlot(0, ShieldItemType);
        Assert.Equal(ActiveItemKind.Shield, stats.ActiveItemKind);
        Assert.Equal(2, stats.ActiveItemCount);
        Assert.True(stats.HasShield);
        sim.ApplyItemToSlot(0, NeedleItemType);
        Assert.Equal(ActiveItemKind.Needle, stats.ActiveItemKind);
        Assert.Equal(1, stats.ActiveItemCount);
        Assert.Equal(1, stats.NeedleCount);
        Assert.False(stats.HasShield);
    }

    // 原测试：Basic and Tactical hold needle until flame clears then self-rescue from bubble
    [Fact]
    public void BasicAndTacticalHoldNeedleUntilFlameClearsThenSelfRescueFromBubble() {
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(flameWindowMs: 300L, trappedTimeoutMs: 7_000L));
            sim.Reset(
                            initialTiles: Enumerable.Range(0, 49).Select(it => InitialCellTile.Empty).ToArray(),
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 3).Item1, spawnPosY: Px(3, 3).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(6, 6).Item1, spawnPosY: Px(6, 6).Item2) }
                        );
            sim.ApplyItemToSlot(0, NeedleItemType);
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            // 在脚下起火并困住 slot 0（火焰持续 300ms）
            sim.Board.ExplodeAt(centerRow: 3, centerCol: 3, power: 1, nowMs: sim.NowMs, ownerSlotId: 1);
            sim.Step(30L, metrics);
            Assert.True(sim.Slots[0].IsTrapped, $"{name} 应先被水柱困住");
            // 火焰燃烧期间（前 5 帧 = 150ms），敌人远离时应先等火熄灭再扎针，避免二次进泡
            for (var repeatIndex = 0; repeatIndex < 5; repeatIndex++) {
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.Equal(0, metrics.NeedlesUsed[0]);
            Assert.True(sim.Slots[0].IsTrapped);
            // 继续推进至火焰熄灭后：立刻扎针脱困且恢复自由
            for (var repeatIndex = 0; repeatIndex < 15; repeatIndex++) {
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.Equal(1, metrics.NeedlesUsed[0]);
            Assert.False(sim.Slots[0].IsTrapped, $"{name} 扎针后必须成功脱困");
            Assert.True(sim.Slots[0].IsAlive, $"{name} 脱困后必须存活");
            Assert.Equal(0, sim.Slots[0].Stats.ActiveItemCount);
        }
    }

    // 原测试：shield blocks flame with higher priority than mount dismount and shrinks duration once on hit
    [Fact]
    public void ShieldBlocksFlameWithHigherPriorityThanMountDismountAndShrinksDurationOnceOnHit() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(flameWindowMs: 600L, enableAutoOutcome: false));
        sim.Reset(
                    initialTiles: Enumerable.Range(0, 49).Select(it => InitialCellTile.Empty).ToArray(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(3, 3).Item1, spawnPosY: Px(3, 3).Item2) }
                );
        sim.ApplyItemToSlot(0, 36); // 骑上坦克
        sim.ApplyItemToSlot(0, ShieldItemType); // 口袋 2 个盾
        var activatedCount = 0;
        var brokenCount = 0;
        var sink = new TestBattleEventSink { OnActorShieldActivated = (slotId, durationMs) => {
        activatedCount++;
        }, OnActorShieldBroken = (slotId, remainingMs) => {
        brokenCount++;
        } };
        // 开盾 -> 消耗 1 次，开启 2000ms 无敌
        Assert.True(sim.TryUseShield(0, sink));
        Assert.Equal(1, activatedCount);
        Assert.Equal(1, sim.Slots[0].Stats.ActiveItemCount);
        Assert.Equal(2_000L, sim.ObservationView(0).SelfShieldRemainingMs);
        // 100ms 后脚下起火 -> 护盾挡火不掉载具不进泡，剩余时长缩减至 1000ms 且只广播一次破盾闪烁
        sim.SyncClock(100L);
        sim.Board.ExplodeAt(centerRow: 3, centerCol: 3, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.StepTrappedAndFlamePhase(sink);
        Assert.True(sim.IsRiding(0), "护盾挡火时不得先触发骑乘下马");
        Assert.False(sim.Slots[0].IsTrapped);
        Assert.Equal(1, brokenCount);
        Assert.Equal(1_000L, sim.ObservationView(0).SelfShieldRemainingMs);
        // 同一波火焰后续 tick 不重复触发 broken 回调
        sim.SyncClock(200L);
        sim.StepTrappedAndFlamePhase(sink);
        Assert.Equal(1, brokenCount);
        Assert.False(sim.Slots[0].IsTrapped);
    }

    // 原测试：Basic and Tactical activate shield to survive inescapable lethal bomb trap
    [Fact]
    public void BasicAndTacticalActivateShieldToSurviveInescapableLethalBombTrap() {
        // 1x1 死角：周围全是墙，脚下 240ms 后爆炸且无法移动 -> 唯一活路是开盾抗爆
        var grid = Enumerable.Range(0, 5 * 5).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        it[2 * 5 + 2] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 5, height: 5, config: new SimConfig(flameWindowMs: 570L, enableAutoOutcome: false));
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 2).Item1, spawnPosY: Px(2, 2).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(0, 0).Item1, spawnPosY: Px(0, 0).Item2) }
                        );
            sim.ApplyItemToSlot(0, ShieldItemType);
            sim.RegisterBomb(bombId: 10, ownerSlotId: 1, row: 2, col: 2, power: 2, fuseMs: 240L);
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            for (var repeatIndex = 0; repeatIndex < 35; repeatIndex++) {
                // 1050ms，覆盖引爆 + 570ms 火焰窗
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.Equal(1, metrics.ShieldsUsed[0]);
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{name} 开盾抗过水柱后必须存活且未进泡");
        }
    }

    // 原测试：Basic and Tactical shoot dart across barbed wire to detonate bomb on enemy while respecting ally safety
    [Fact]
    public void BasicAndTacticalShootDartAcrossBarbedWireToDetonateBombOnEnemyWhileRespectingAllySafety() {
        // 场景 A：Bot 在 (2,1)，铁丝网在 (2,3)，水泡在 (2,5)（剩余 2500ms 威力 2），敌人在 (2,6)
        // 飞镖穿过铁丝网击中 (2,5) 水泡（rangePx=160px -> delayMs=192ms），提前引爆瞬间困住敌人！
        var grid = Enumerable.Range(0, 5 * 8).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        for (int r = 0, rLimit = 5; r < rLimit; r++) it[r * 8 + 3] = new InitialCellTile(TileKind.BarbedWire);
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 8, height: 5, config: new SimConfig(enableAutoOutcome: false));
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: true, spawnPosX: Px(2, 6).Item1, spawnPosY: Px(2, 6).Item2) }
                        );
            sim.ApplyItemToSlot(0, DartItemType);
            sim.RegisterBomb(bombId: 1001, ownerSlotId: 0, row: 2, col: 5, power: 2, fuseMs: 2_500L);
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            for (var repeatIndex = 0; repeatIndex < 15; repeatIndex++) {
                // 450ms << 2500ms 原引信
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.True(metrics.DartsThrown[0] >= 1, $"{name} 应隔着铁丝网发射飞镖狙爆水泡");
            Assert.Equal(0, sim.ActiveBombCount);
            Assert.True(sim.Slots[1].IsTrapped, $"{name} 提前引爆的水柱必须成功困住敌人");
            // 场景 B：若队友站在水泡覆盖范围内，严禁开镖坑队友
            var simAlly = new BattleSimulation(width: 8, height: 5, config: new SimConfig(enableAutoOutcome: false));
            simAlly.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(2, 6).Item1, spawnPosY: Px(2, 6).Item2), new SimSlotSpec(slotId: 2, teamId: 0, isSimulated: false, spawnPosX: Px(1, 5).Item1, spawnPosY: Px(1, 5).Item2) }
                        );
            simAlly.ApplyItemToSlot(0, DartItemType);
            simAlly.RegisterBomb(bombId: 1002, ownerSlotId: 0, row: 2, col: 5, power: 2, fuseMs: 2_500L);
            var brainB = factory().Also(it => it.Reset());
            var intent = brainB.DecideBattle(simAlly.ObservationView(0));
            Assert.False(intent.UseActiveItem, $"{name} 队友位于水柱范围内时不得射飞镖坑队友");
        }
    }

    // 原测试：spring jump validates 1 to 3 obstacle counts, charges, airborne flame immunity and landing snap
    [Fact]
    public void SpringJumpValidates1To3ObstacleCountsChargesAirborneFlameImmunityAndLandingSnap() {
        // row 2: . [self(2,1)] X B . # # # .
        var grid = Enumerable.Range(0, 5 * 9).Select(it => InitialCellTile.Empty).ToArray().Apply(it => {
        it[2 * 9 + 2] = new InitialCellTile(TileKind.BarbedWire);
        it[2 * 9 + 3] = new InitialCellTile(TileKind.Box, 1);
        it[2 * 9 + 5] = new InitialCellTile(TileKind.Wall);
        it[2 * 9 + 6] = new InitialCellTile(TileKind.Wall);
        it[2 * 9 + 7] = new InitialCellTile(TileKind.Wall);
        it[2 * 9 + 8] = new InitialCellTile(TileKind.Wall);
            });
        var sim = new BattleSimulation(width: 9, height: 5, config: new SimConfig(flameWindowMs: 600L, enableAutoOutcome: false));
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2) }
                );
        sim.ApplyItemToSlot(0, SpringItemType); // 3 charges
        // 向右跨越 (2,2)铁丝网 + (2,3)箱子 = 2 格，落到 (2,4)，消耗 2 次剩 1 次
        Assert.Equal(2, sim.ComputeSpringJumpCount(2, 1, BotMoveDirection.Right, 3));
        Assert.Equal(0, sim.ComputeSpringJumpCount(2, 1, BotMoveDirection.Right, 1));
        Assert.Equal(0, sim.ComputeSpringJumpCount(2, 1, BotMoveDirection.Left, 3));
        var jumped = sim.TryUseSpring(0, BotMoveDirection.Right);
        Assert.Equal(2, jumped);
        Assert.Equal(1, sim.Slots[0].Stats.ActiveItemCount);
        Assert.True(sim.IsSpringJumping(0));
        Assert.Equal(33, sim.Slots[0].Action);
        // 滞空期间起跳格爆发火焰不得击中空中角色
        sim.Board.ExplodeAt(centerRow: 2, centerCol: 1, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.Step(30L);
        Assert.False(sim.Slots[0].IsTrapped, "弹簧鞋滞空期必须免疫火焰");
        // 推进至落地（120px / 7px ≈ 18 tick = 540ms）
        for (var repeatIndex = 0; repeatIndex < 20; repeatIndex++) {
            sim.Step(30L);
        }
        Assert.False(sim.IsSpringJumping(0));
        Assert.Equal(2, sim.Slots[0].GridRow);
        Assert.Equal(4, sim.Slots[0].GridCol);
        Assert.Equal(Px(2, 4).Item1, sim.Slots[0].PosX);
        Assert.Equal(Px(2, 4).Item2, sim.Slots[0].PosY);
        Assert.Equal(BotMoveDirection.Right.IdleAction, sim.Slots[0].Action);
        // (2,5)..(2,8) 是 4 格墙且仅剩 1 次，不能跳
        Assert.Equal(0, sim.TryUseSpring(0, BotMoveDirection.Right));
    }

    // 原测试：Basic and Tactical use spring in emergency to jump over blocking bomb and survive
    [Fact]
    public void BasicAndTacticalUseSpringInEmergencyToJumpOverBlockingBombAndSurvive() {
        // 死胡同：row 2: # [self(2,1)] [bomb(2,2)] . . #
        // 上下全是墙，水泡挡在 (2,2)（威力 2，覆盖 (2,1)..(2,4)? 改为威力 1 覆盖 (2,1),(2,2),(2,3)，但垂直 (1,3) 空着可躲，或跳到安全 (2,3)）
        var grid = Enumerable.Range(0, 5 * 6).Select(it => new InitialCellTile(TileKind.Wall)).ToArray().Apply(it => {
        it[2 * 6 + 1] = InitialCellTile.Empty;
        it[2 * 6 + 2] = InitialCellTile.Empty;
        it[2 * 6 + 3] = InitialCellTile.Empty;
        it[1 * 6 + 3] = InitialCellTile.Empty;
            });
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: 6, height: 5, config: new SimConfig(enableAutoOutcome: false));
            sim.Reset(
                            initialTiles: grid,
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(2, 1).Item1, spawnPosY: Px(2, 1).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(1, 3).Item1, spawnPosY: Px(1, 3).Item2) }
                        );
            sim.ApplyItemToSlot(0, SpringItemType);
            // 水泡在 (2,2) 威力 1，1.5s 后引爆（覆盖 (2,1)/(2,2)/(2,3)），不跳过水泡必死；跳到 (2,3) 后可立即拐进 (1,3) 逃生
            sim.RegisterBomb(bombId: 20, ownerSlotId: 1, row: 2, col: 2, power: 1, fuseMs: 1_500L);
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            for (var repeatIndex = 0; repeatIndex < 80; repeatIndex++) {
                // 2.4s
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
            }
            Assert.True(metrics.SpringsUsed[0] >= 1, $"{name} 被水泡堵死在走廊时必须使用弹簧鞋跳越水泡逃生");
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{name} 弹簧鞋跳逃后必须存活");
        }
    }

    // 原测试：Basic and Tactical cross Camp barbed-wire barrier using spring to engage opposite team
    [Fact]
    public void BasicAndTacticalCrossCampBarbedWireBarrierUsingSpringToEngageOppositeTeam() {
        // 真实 Camp02 地图：第 7 列是整列 BARBED_WIRE，左半场(0..6)与右半场(8..14)完全被铁丝网隔离
        // 并在己方半场放入地面弹簧鞋与一枚会覆盖口袋的针（验证单口袋保护不被针顶掉！）
        var camp02 = MapCatalog.ByName["Camp02"];
        IReadOnlyList<(string, Func<BotBrain>)> brains = new (string, Func<BotBrain>)[] { ("basic", () => new BasicBotBrain()), ("tactical", () => new TacticalBotBrain()) };
        foreach (var (name, factory) in brains) {
            var sim = new BattleSimulation(width: camp02.Width, height: camp02.Height, config: new SimConfig(matchTimeoutMs: 45_000L, enableAutoOutcome: false));
            // Bot 在左半场 (5, 3)，敌人在右半场 (5, 11)
            sim.Reset(
                            initialTiles: camp02.CopyInitialTileGrid(),
                            slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: Px(5, 3).Item1, spawnPosY: Px(5, 3).Item2), new SimSlotSpec(slotId: 1, teamId: 1, isSimulated: false, spawnPosX: Px(5, 11).Item1, spawnPosY: Px(5, 11).Item2) }
                        );
            // 在左半场可达空地 (5, 4) 放一枚弹簧鞋，(5, 2) 放一枚针（测试优先抢弹簧且拿到后不被针覆盖）
            sim.Board.AddGroundItem(itemSeq: 801, row: 5, col: 4, itemType: SpringItemType, nowMs: 0L);
            sim.Board.AddGroundItem(itemSeq: 802, row: 5, col: 2, itemType: NeedleItemType, nowMs: 0L);
            // 给一点基础火力，模拟开局发育后能炸开铁丝网旁箱子
            sim.Slots[0].Stats.BombCapacity = 2;
            sim.Slots[0].Stats.BombPower = 2;
            var brain = factory().Also(it => it.Reset());
            var metrics = new SimMetricsSink();
            var crossedToRightHalf = false;
            for (var repeatIndex = 0; repeatIndex < 600; repeatIndex++) {
                // 18 秒内必须捡到弹簧、开出跳点并跳过第 7 列铁丝网到达右半场 (col >= 8)
                sim.SetIntent(0, brain.DecideBattle(sim.ObservationView(0)));
                sim.Step(30L, metrics);
                if (sim.Slots[0].GridCol >= 8) {
                    crossedToRightHalf = true;
                    continue;
                }
            }
            Assert.True(metrics.SpringsUsed[0] >= 1, $"{name}@Camp02 必须使用弹簧鞋跨越铁丝网 (springs={metrics.SpringsUsed[0]}, pos=({sim.Slots[0].GridRow},{sim.Slots[0].GridCol}), " +
                                $"item={sim.Slots[0].Stats.ActiveItemKind}x{sim.Slots[0].Stats.ActiveItemCount}, " +
                                $"bombs={metrics.BombsPlaced[0]}, alive={sim.Slots[0].IsAlive}, trapped={sim.Slots[0].IsTrapped})");
            Assert.True(crossedToRightHalf, $"{name}@Camp02 必须成功跨过第 7 列铁丝网进入敌方右半场 (finalCol={sim.Slots[0].GridCol})");
            Assert.True(sim.Slots[0].IsAlive && !sim.Slots[0].IsTrapped, $"{name}@Camp02 跨网过程不得自杀");
        }
    }

    // 原测试：full headless Camp18 match with natural fixed Spring spawns crosses barbed wire
    [Fact]
    public void FullHeadlessCamp18MatchWithNaturalFixedSpringSpawnsCrossesBarbedWire() {
        // Camp18 自然开局：两队分立第 7 列铁丝网两侧，每侧 (6,3)/(6,11) 各藏 1 个定点 Spring（100% 掉落）
        var spec = HeadlessMatchSpec.ForMapName(
                    mapName: "Camp18",
                    slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: () => new TacticalBotBrain()), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: () => new TacticalBotBrain()) },
                    seed: 7,
                    config: new SimConfig(matchTimeoutMs: 90_000L),
                    maxTicks: 2_400
                );
        // 验证两方出生点确实被第 7 列铁丝网分在左右两侧
        var camp18 = MapCatalog.ByName["Camp18"];
        Assert.True(camp18.Spawns[0].Col < 7 && camp18.Spawns[2].Col > 7);
        var sim = new BattleSimulation(width: camp18.Width, height: camp18.Height, config: new SimConfig(matchTimeoutMs: 90_000L));
        sim.ResetFromMapTemplate(
                    template: camp18,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: camp18.Spawns[0].ToBomberPixel().Item1, spawnPosY: camp18.Spawns[0].ToBomberPixel().Item2), new SimSlotSpec(slotId: 1, teamId: 1, spawnPosX: camp18.Spawns[2].ToBomberPixel().Item1, spawnPosY: camp18.Spawns[2].ToBomberPixel().Item2) },
                    randomSeed: 7
                );
        var b0 = new TacticalBotBrain().Also(it => it.Reset());
        var b1 = new TacticalBotBrain().Also(it => it.Reset());
        var metrics = new SimMetricsSink();
        var someoneCrossed = false;
        for (var repeatIndex = 0; repeatIndex < 2_000; repeatIndex++) {
            if (sim.IsFinished) continue;
            if (sim.Slots[0].IsAlive) sim.SetIntent(0, b0.DecideBattle(sim.ObservationView(0)));
            if (sim.Slots[1].IsAlive) sim.SetIntent(1, b1.DecideBattle(sim.ObservationView(1)));
            sim.Step(30L, metrics);
            if (sim.Slots[0].GridCol > 7 || sim.Slots[1].GridCol < 7) {
                someoneCrossed = true;
            }
        }
        var totalSprings = metrics.SpringsUsed[0] + metrics.SpringsUsed[1];
        Assert.True(totalSprings >= 1, $"Camp18 自然开局对局中 Bot 应挖出定点弹簧鞋并完成跨网跳跃 (springs={totalSprings})");
        Assert.True(someoneCrossed, "Camp18 自然开局对局中至少有一方 Bot 成功跨越第 7 列铁丝网进入对方半场");
        // 也确认 HeadlessMatchRunner 对带针受困 Bot 完整兼容
        var runnerRes = HeadlessMatchRunner.RunMatch(spec);
        Assert.NotNull(runnerRes.Outcome);
    }

    // 原测试：online BotBattleRunner broadcasts exact wire packets for Spring, Shield, Needle and Dart
    [Fact]
    public void OnlineBotBattleRunnerBroadcastsExactWirePacketsForSpringShieldNeedleAndDart() {
        using var ctx = new BotRoomContext(userId: 99100, charName: "ActiveHost");
        var room = ctx.CreateNormalPvpRoom("Active Item Wire Test");

        var scriptedIntent = new BotBattleIntent();
        BotBrainRegistry.Register("test_active_wire", () => new ScriptedBrain("test_active_wire",
            _ => scriptedIntent));
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_active_wire"))!.Value;
        ctx.Drain();

        // 使用 Camp02，(5, 6) 紧邻第 7 列铁丝网 (5, 7)，右侧 (5, 8) 若清除为草丛/空地可直接一跳跨网
        var campRef = MapCatalog.RefByName("Camp02")!;
        var startPx = Px(5, 6);
        var spawns = new Dictionary<int, (int, int)> { [0] = Px(1, 1), [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, campRef.MapId, spawns);
        // 清掉 (5, 8) 上的可移动箱让 (5, 8) 成为可落地空地，保留 (5, 7) 铁丝网
        ctx.OnGame(() => battle.Sim.OnBoxDestroyed(5, 8));
        Assert.Equal(TileKind.BarbedWire, battle.Sim.Board.TileKindAt(5, 7));
        Assert.True(battle.Sim.Board.IsWalkable(5, 8));

        var udpMoves = new List<(int X, int Y, int Action)>();
        var runner = ctx.InstallRunner(battle, campRef.MapId, spawns, t0: 1_000L,
            sendMove: (_, _, x, y, act, _) => udpMoves.Add((x, y, act)));
        ctx.OnGame(() => battle.OnIntroFinished());
        ctx.Drain();
        var now = 1_000L;

        // A) 弹簧鞋跨铁丝网 -> 精确 op 146 state=8，且滞空期零 UDP Move
        ctx.OnGame(() => battle.Sim.ApplyItemToSlot(botSlot, SpringItemType));
        scriptedIntent = new BotBattleIntent(useActiveItem: true, activeItemDir: BotMoveDirection.Right);
        now += 30L;
        ctx.Tick(runner, nowMs: now, dtMs: 30L);
        scriptedIntent = new BotBattleIntent();

        var springPkt = ctx.Drain().OfType<BomberSpringJumpPacket>().FirstOrDefault();
        Assert.NotNull(springPkt); // Bot 使用弹簧鞋必须广播 S→C op 146 state=8
        Assert.Equal(botSlot, springPkt!.SlotId);
        Assert.Equal(startPx.Item1, springPkt.X);
        Assert.Equal(startPx.Item2, springPkt.Y);
        Assert.Equal(5, springPkt.DstRow);
        Assert.Equal(8, springPkt.DstCol);
        Assert.Equal(1, springPkt.JumpCount); // 跨越 1 格铁丝网 jumpCount=1
        Assert.Equal(BotMoveDirection.Right.DirIndex, springPkt.Dir);

        var movesAtTakeoff = udpMoves.Count;
        for (var i = 0; i < 8; i++) {
            now += 30L;
            ctx.Tick(runner, nowMs: now, dtMs: 30L);
        }
        Assert.Equal(movesAtTakeoff, udpMoves.Count); // 弹簧滞空期不得发送 UDP Move 打断客户端跳跃动画

        // 推进至落地（12 tick = 360ms）
        for (var i = 0; i < 6; i++) {
            now += 30L;
            ctx.Tick(runner, nowMs: now, dtMs: 30L);
        }
        Assert.False(battle.Sim.IsSpringJumping(botSlot));
        Assert.Equal(5, battle.SlotState(botSlot)!.GridX);
        Assert.Equal(8, battle.SlotState(botSlot)!.GridY);
        Assert.True(udpMoves.Count > movesAtTakeoff, "落地后应恢复正常 UDP 位置同步");
        Assert.Equal(Px(5, 8).Item1, udpMoves[^1].X);
        Assert.Equal(Px(5, 8).Item2, udpMoves[^1].Y);

        // B) 护盾开启 (op 146 state=9) + 挡火闪烁 (op 146 state=10)
        ctx.Drain();
        ctx.OnGame(() => battle.Sim.ApplyItemToSlot(botSlot, ShieldItemType));
        scriptedIntent = new BotBattleIntent(useActiveItem: true);
        now += 30L;
        ctx.Tick(runner, nowMs: now, dtMs: 30L);
        scriptedIntent = new BotBattleIntent();

        var shieldOn = ctx.Drain().OfType<SetBomberStatePacket>().FirstOrDefault();
        Assert.NotNull(shieldOn); // Bot 开盾必须广播 S→C op 146 state=9
        Assert.Equal(BomberState.Shield, shieldOn!.State);
        Assert.Equal(botSlot, shieldOn.SlotId);

        // 脚下起火 -> 广播 op 146 state=10，不进泡
        ctx.OnGame(() => battle.Sim.ExplodeAt(centerRow: 5, centerCol: 8, power: 1, nowMs: now));
        now += 30L;
        ctx.Tick(runner, nowMs: now, dtMs: 30L);
        var shieldBreak = ctx.Drain().OfType<SetBomberStatePacket>().FirstOrDefault();
        Assert.NotNull(shieldBreak); // Bot 护盾挡火必须广播 S→C op 146 state=10
        Assert.Equal(BomberState.ShieldEnd, shieldBreak!.State);
        Assert.Equal(botSlot, shieldBreak.SlotId);
        Assert.False(battle.SlotState(botSlot)!.IsTrapped);

        // C) 自救针 (op 146 state=12)：先跳过 Step B 的 570ms 火焰窗，避免刚脱困又被同一波火焰二次困住
        now += 700L;
        ctx.Drain();
        Assert.True(ctx.OnGame(() =>
            battle.TrapBotSlot(botSlot, x: Px(5, 8).Item1, y: Px(5, 8).Item2, nowMs: now)));
        ctx.Drain();
        ctx.OnGame(() => battle.Sim.ApplyItemToSlot(botSlot, NeedleItemType));
        scriptedIntent = new BotBattleIntent(useActiveItem: true);
        now += 30L;
        ctx.Tick(runner, nowMs: now, dtMs: 30L);
        scriptedIntent = new BotBattleIntent();

        var needlePkt = ctx.Drain().OfType<SetBomberStatePacket>().FirstOrDefault();
        Assert.NotNull(needlePkt); // Bot 自救针脱困必须广播 S→C op 146 state=12
        Assert.Equal(BomberState.Free, needlePkt!.State);
        Assert.Equal(botSlot, needlePkt.SlotId);
        Assert.False(battle.SlotState(botSlot)!.IsTrapped);

        // D) 飞镖 (S→C op 147 ThrowDart 8B + 延时引爆)
        ctx.Drain();
        // 清空 (5,9) 让水泡放在 (5,10)，从 (5,8) 向右射 2 格 = 80px
        ctx.OnGame(() =>
        {
            battle.Sim.OnBoxDestroyed(5, 9);
            battle.Sim.OnBoxDestroyed(5, 10);
            battle.Sim.RegisterBomb(bombId: 1234, ownerSlotId: botSlot, row: 5, col: 10,
                power: 2, fuseMs: 2_800L);
            battle.Sim.ApplyItemToSlot(botSlot, DartItemType);
        });
        scriptedIntent = new BotBattleIntent(useActiveItem: true, activeItemDir: BotMoveDirection.Right);
        now += 30L;
        ctx.Tick(runner, nowMs: now, dtMs: 30L);
        scriptedIntent = new BotBattleIntent();

        var dartPkt = ctx.Drain().OfType<ThrowDartPacket>().FirstOrDefault();
        Assert.NotNull(dartPkt); // Bot 发射飞镖必须广播 S→C op 147 ThrowDart
        Assert.Equal(0, dartPkt!.Reserved); // reserved 必须为 0 否则客户端不建 CGODart
        Assert.Equal(8 * 40, dartPkt.StartPixelX); // startPixelX = 40 * col
        Assert.Equal((5 + 1) * 40, dartPkt.StartPixelY); // startPixelY = 40 * (row + 1)
        Assert.Equal(BotMoveDirection.Right.DirIndex, dartPkt.Direction);
        Assert.Equal(80, dartPkt.RangePx); // rangePx = 2 格 = 80px

        // 延时 1200 * 80 / 1000 = 96ms 后，AdvanceBombsAt 必须引爆 1234 号水泡
        var detonated = new List<int>();
        var sink = new TestBattleEventSink {
            OnBombStateChanged = (bombId, _, newState) => {
                if (newState == 0) {
                    detonated.Add(bombId);
                }
            },
        };
        ctx.OnGame(() => battle.Sim.AdvanceBombsAt(now + 120L, sink));
        Assert.Equal(new[] { 1234 }, detonated.ToArray()); // 飞镖延时到期后必须精确引爆目标水泡

        // E) 真人 op 112 action=0x00(盾) / 0xA0(破盾) / 0x80(弹簧) 状态同步不报错
        ctx.Handle(new BomberActionHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberActionRequest>(w => {
                w.WriteByte(0x00);
                w.WriteUInt16(40);
                w.WriteUInt16(79);
                w.WriteByte(1);
                w.WriteByte(ShieldItemType);
                w.WriteByte(0);
            }));
        Assert.True(battle.Sim.IsShieldActive(0), "真人使用盾牌 op112:0x00 后 sim 应同步护盾激活");
        ctx.Handle(new BomberActionHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberActionRequest>(w => {
                w.WriteByte(0xA0);
                w.WriteUInt16(40);
                w.WriteUInt16(79);
            }));
        ctx.Handle(new BomberActionHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberActionRequest>(w => {
                w.WriteByte(0x80);
                w.WriteUInt16(40);
                w.WriteUInt16(79);
                w.WriteByte(3);
                w.WriteByte(5);
                w.WriteByte((1 << 4) | 2);
            }));
        Assert.Equal(3, battle.SlotState(0)!.GridX);
        Assert.Equal(5, battle.SlotState(0)!.GridY);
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
