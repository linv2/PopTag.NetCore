// 移植自 BnbEmu test/kotlin/bnbemu/sim/BotRideActionTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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
// 服务端 Bot 骑乘态位置同步回归。
//
// 背景：骑乘（`ItemAttr action == 2` 的载具道具）是客户端本地行为 —— 收到 S→C op 143 后
// `sub_65FE86 case 2 → CBomber::vtable+260(shipId, px, py)` 把角色挂上载具，动作段切到 `4..11`。
// 客户端 8B UDP Move 包的落地函数 `sub_4618B1` 有一道闸门：
// 「当前 action ∈ 4..11」与「收到 action ∈ 4..11」必须同真同假，否则**整包丢弃**（坐标都不写）。
// 服务端若继续发步行段 `20..23` / `12..15`，角色就会定格在上载具那一刻。
//
public sealed class BotRideActionTest {
    private InitialCellTile[] OpenGrid(int w = 7, int h = 7) => Enumerable.Range(0, w * h).Select(it => InitialCellTile.Empty).ToArray();

    private (int, int) Px(int row, int col) => ((col * 40), (row * 40 + 39));

    // 记录每个槽位发出的全部 `onActorMoved` action。
    // 记录每个槽位发出的全部 `onActorMoved` action。
    private sealed class ActionRecorder : BattleEventSink {
        public ActionRecorder() {
            Actions = Enumerable.Range(0, 8).Select(it => new List<int>()).ToArray();
        }

        public List<int>[] Actions { get; }

        public void OnActorMoved(int slotId, int posX, int posY, int action) {
            Actions[slotId].Add(action);
        }
    }

    private BattleSimulation NewSim(bool enableAutoOutcome = true) {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(gameOverDelayMs: 0L, enableAutoOutcome: enableAutoOutcome));
        var (p0x, p0y) = Px(3, 1);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        return sim;
    }

    // 原测试：方向序号与步行动作编码保持既有约定
    [Fact]
    public void 方向序号与步行动作编码保持既有约定() {
        Assert.Equal(0, BotMoveDirection.Left.DirIndex);
        Assert.Equal(1, BotMoveDirection.Up.DirIndex);
        Assert.Equal(2, BotMoveDirection.Right.DirIndex);
        Assert.Equal(3, BotMoveDirection.Down.DirIndex);
        Assert.Equal(20, BotMoveDirection.Left.MoveActionFor(riding: false));
        Assert.Equal(21, BotMoveDirection.Up.MoveActionFor(riding: false));
        Assert.Equal(22, BotMoveDirection.Right.MoveActionFor(riding: false));
        Assert.Equal(23, BotMoveDirection.Down.MoveActionFor(riding: false));
        Assert.Equal(12, BotMoveDirection.Left.IdleActionFor(riding: false));
        Assert.Equal(13, BotMoveDirection.Up.IdleActionFor(riding: false));
        Assert.Equal(14, BotMoveDirection.Right.IdleActionFor(riding: false));
        Assert.Equal(15, BotMoveDirection.Down.IdleActionFor(riding: false));
        // 历史字段必须与步行态一致（既有测试依赖）
        Assert.Equal(BotMoveDirection.Left.MoveAction, BotMoveDirection.Left.MoveActionFor(false));
        Assert.Equal(BotMoveDirection.Down.IdleAction, BotMoveDirection.Down.IdleActionFor(false));
    }

    // 原测试：骑乘态动作编码为 4+dir 与 8+dir
    [Fact]
    public void 骑乘态动作编码为4Dir与8Dir() {
        Assert.Equal(4, BotMoveDirection.Left.MoveActionFor(riding: true));
        Assert.Equal(5, BotMoveDirection.Up.MoveActionFor(riding: true));
        Assert.Equal(6, BotMoveDirection.Right.MoveActionFor(riding: true));
        Assert.Equal(7, BotMoveDirection.Down.MoveActionFor(riding: true));
        Assert.Equal(8, BotMoveDirection.Left.IdleActionFor(riding: true));
        Assert.Equal(9, BotMoveDirection.Up.IdleActionFor(riding: true));
        Assert.Equal(10, BotMoveDirection.Right.IdleActionFor(riding: true));
        Assert.Equal(11, BotMoveDirection.Down.IdleActionFor(riding: true));
        // 客户端 sub_4618B1 闸门判据：4..11 为骑乘段，12..15 / 20..23 为步行段
        for (int a = 4, aLimit = 11; a <= aLimit; a++) Assert.True(BotMoveDirection.IsRideAction(a), $"action={a} 应判为骑乘段");
        for (int a = 12, aLimit = 15; a <= aLimit; a++) Assert.False(BotMoveDirection.IsRideAction(a), $"action={a} 不应判为骑乘段");
        for (int a = 20, aLimit = 23; a <= aLimit; a++) Assert.False(BotMoveDirection.IsRideAction(a), $"action={a} 不应判为骑乘段");
        Assert.True(BotMoveDirection.IsWalkAction(20));
        Assert.True(BotMoveDirection.IsWalkAction(15));
        Assert.False(BotMoveDirection.IsWalkAction(4));
    }

    // 原测试：载具道具下标 25 到 37 全部被识别为 VEHICLE
    [Fact]
    public void 载具道具下标25到37全部被识别为VEHICLE() {
        for (int itemType = 25, itemTypeLimit = 37; itemType <= itemTypeLimit; itemType++) {
            Assert.True(BattleAttrCatalog.IsVehicleItem(itemType), $"itemType={itemType} 应为载具（action==2），实际 category=" +
                                BattleAttrCatalog.ItemCategory(itemType));
        }
        // 抽样确认非载具道具不会被误判
        var nonVehicle = BattleAttrCatalog.ItemSpecs.First(it => it.Category == BattleItemCategory.Bomb);
        Assert.False(BattleAttrCatalog.IsVehicleItem(nonVehicle.ItemType));
    }

    // 原测试：Bot 吃到载具道具后经历 450ms 上马硬直，解锁后移动包动作切到 4 到 11
    [Fact]
    public void Bot吃到载具道具后经历450ms上马硬直解锁后移动包动作切到4到11() {
        var sim = NewSim();
        var sink = new ActionRecorder();
        // 步行态：向右走一帧 → action 22
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        sim.StepSingleActorIntent(0, 33L, sink);
        Assert.Equal(22, sink.Actions[0].Last());
        Assert.False(sim.IsRiding(0));
        // 在角色脚下放一件载具（坦克 itemType=36）
        var slot = sim.Slot(0)!;
        var targetRow = slot.GridRow;
        var targetCol = slot.GridCol;
        sim.Board.AddGroundItem(itemSeq: 900, row: targetRow, col: targetCol, itemType: 36, nowMs: sim.NowMs);
        sim.StepSingleActorIntent(0, 33L, sink);
        Assert.True(sim.IsRiding(0), "吃到载具后必须进入骑乘态");
        Assert.Equal(36, sim.VehicleItemType(0));
        Assert.True(sim.IsRideAnimLocked(0), "上马后必须进入 450ms 上马动画硬直 (m_nShipRideCount=15)");
        Assert.Equal(targetCol * 40, slot.PosX);
        Assert.Equal(targetRow * 40 + 39, slot.PosY);
        Assert.False(sim.ObservationView(0).SelfCanPlaceBombNow, "上马动画硬直期间不得放泡");
        // 450ms 硬直期间：不移动、不放泡、不发 UDP Move
        sink.Actions[0].Clear();
        var lockedX = slot.PosX;
        var lockedY = slot.PosY;
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: true);
        for (var repeatIndex = 0; repeatIndex < 10; repeatIndex++) {
            sim.SyncClock(sim.NowMs + 30L);
            sim.StepSingleActorIntent(0, 30L, sink);
        }
        Assert.True(sim.IsRideAnimLocked(0));
        Assert.Equal(lockedX, slot.PosX);
        Assert.Equal(lockedY, slot.PosY);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.True(sink.Actions[0].Count == 0, "上马动画期间不得发送会被客户端丢弃的 UDP Move");
        // 满 450ms 后解锁：后续移动 / 待机都必须落在骑乘段 4..11
        sim.SyncClock(sim.NowMs + 200L);
        Assert.False(sim.IsRideAnimLocked(0));
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 3; repeatIndex++) {
            sim.StepSingleActorIntent(0, 33L, sink);
        }
        sim.SetIntent(0, BotMoveDirection.None, placeBomb: false);
        sim.StepSingleActorIntent(0, 33L, sink);
        Assert.True(sink.Actions[0].Count > 0);
        foreach (var action in sink.Actions[0]) {
            Assert.True(BotMoveDirection.IsRideAction(action), $"骑乘态发出的 action={action} 必须落在 4..11，否则会被 sub_4618B1 整包丢弃");
        }
        Assert.Equal(6, sink.Actions[0].First());
        Assert.Equal(10, sink.Actions[0].Last());
    }

    // 原测试：非载具道具不进入骑乘态
    [Fact]
    public void 非载具道具不进入骑乘态() {
        var sim = NewSim();
        var bombItem = BattleAttrCatalog.ItemSpecs.First(it => it.Category == BattleItemCategory.Bomb);
        sim.ApplyItemToSlot(0, bombItem.ItemType);
        Assert.False(sim.IsRiding(0));
        Assert.Equal(-1, sim.VehicleItemType(0));
    }

    // 原测试：连续吃两件载具保持骑乘并更新载具类型
    [Fact]
    public void 连续吃两件载具保持骑乘并更新载具类型() {
        var sim = NewSim();
        sim.ApplyItemToSlot(0, 25); // 飞艇
        Assert.True(sim.IsRiding(0));
        Assert.Equal(25, sim.VehicleItemType(0));
        sim.ApplyItemToSlot(0, 37); // 幼虫
        Assert.True(sim.IsRiding(0), "换载具不应退出骑乘态");
        Assert.Equal(37, sim.VehicleItemType(0));
    }

    // 原测试：阵亡与复活都会清掉骑乘态
    [Fact]
    public void 阵亡与复活都会清掉骑乘态() {
        // 关掉自动胜负判定：单槽阵亡会立刻触发平局结算，reviveActor 只在 RUNNING 期可用
        var sim = NewSim(enableAutoOutcome: false);
        sim.ApplyItemToSlot(0, 36);
        Assert.True(sim.IsRiding(0));
        Assert.True(sim.KillActor(0));
        Assert.False(sim.IsRiding(0), "阵亡时客户端会清 m_goShip，服务端必须同步退出骑乘态");
        Assert.Equal(-1, sim.VehicleItemType(0));
        Assert.True(sim.ReviveActor(0));
        Assert.False(sim.IsRiding(0), "重生时客户端重建 bomber，骑乘态必须为 false");
    }

    // 原测试：开局重置清掉骑乘态并回到步行待机动作
    [Fact]
    public void 开局重置清掉骑乘态并回到步行待机动作() {
        var sim = NewSim();
        sim.ApplyItemToSlot(0, 36);
        Assert.True(sim.IsRiding(0));
        var (p0x, p0y) = Px(3, 1);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        Assert.False(sim.IsRiding(0));
        Assert.Equal(-1, sim.VehicleItemType(0));
        Assert.Equal(BotMoveDirection.Down.IdleAction, sim.Slot(0)!.Action);
    }

    // 原测试：真人拾取路径经 BattleSimulation 同样置骑乘态
    [Fact]
    public void 真人拾取路径经BattleSimulation同样置骑乘态() {
        var sim = NewSim();
        Assert.False(sim.IsRiding(0));
        sim.ApplyItemToSlot(0, 36);
        Assert.True(sim.IsRiding(0), "C→S op 110 路径也必须同步骑乘态");
        Assert.Equal(36, sim.VehicleItemType(0));
        sim.SetRiding(0, riding: false);
        Assert.False(sim.IsRiding(0));
        Assert.Equal(-1, sim.VehicleItemType(0));
    }

    // 原测试：观测视图暴露骑乘态
    [Fact]
    public void 观测视图暴露骑乘态() {
        var sim = NewSim();
        var view = sim.ObservationView(0);
        Assert.False(view.SelfIsRiding);
        Assert.Equal(-1, view.SelfVehicleItemType);
        sim.ApplyItemToSlot(0, 33); // 小鸡
        var view2 = sim.ObservationView(0);
        Assert.True(view2.SelfIsRiding);
        Assert.True(view2.SlotIsRiding(0));
        Assert.Equal(33, view2.SelfVehicleItemType);
        Assert.Equal(33, view2.SlotVehicleItemType(0));
    }

    // 原测试：载具覆盖移速并在下马后恢复角色原有移速
    [Fact]
    public void 载具覆盖移速并在下马后恢复角色原有移速() {
        var sim = NewSim();
        var view = sim.ObservationView(0);
        var baseSpeed = view.SelfSpeedPxPerSec;
        // 飞艇 (itemType=25) -> Ship/Airship speedLevel=10 -> 333 px/s
        sim.ApplyItemToSlot(0, 25);
        Assert.Equal(BattleAttrCatalog.SpeedLevelToPxPerSec(10), view.SelfSpeedPxPerSec);
        // 慢速乌龟 (itemType=27) -> Ship/Turtle0 speedLevel=2 -> 67 px/s
        sim.ApplyItemToSlot(0, 27);
        Assert.Equal(BattleAttrCatalog.SpeedLevelToPxPerSec(2), view.SelfSpeedPxPerSec);
        // 下马后恢复角色原本积累的移速
        Assert.True(sim.DismountActor(0));
        Assert.False(sim.IsRiding(0));
        Assert.Equal(baseSpeed, view.SelfSpeedPxPerSec);
    }

    // 原测试：飞艇类载具可飞越箱子且不拾取地面道具，普通墙体仍阻挡
    [Fact]
    public void 飞艇类载具可飞越箱子且不拾取地面道具普通墙体仍阻挡() {
        var grid = OpenGrid().Also(g => {
        g[3 * 7 + 2] = new InitialCellTile(TileKind.Box, Durability: 1);
        g[3 * 7 + 4] = new InitialCellTile(TileKind.Wall);
            });
        var sim = new BattleSimulation(width: 7, height: 7);
        var (p0x, p0y) = Px(3, 1);
        sim.Reset(
                    initialTiles: grid,
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        // 在箱子后面 (3,3) 放一件药水道具
        sim.Board.AddGroundItem(itemSeq: 901, row: 3, col: 3, itemType: 1, nowMs: sim.NowMs);
        // 步行无法越过 (3,2) 的箱子
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        for (var repeatIndex = 0; repeatIndex < 10; repeatIndex++) {
            sim.StepSingleActorIntent(0, 33L);
        }
        Assert.Equal(1, sim.Slot(0)!.GridCol);
        // 骑上飞艇 (itemType=25: m_fAbPassBox=1, m_fAbNotEatItem=1)
        sim.ApplyItemToSlot(0, 25);
        for (var repeatIndex = 0; repeatIndex < 20; repeatIndex++) {
            sim.StepSingleActorIntent(0, 33L);
        }
        Assert.Equal(3, sim.Slot(0)!.GridCol);
        Assert.Equal(901, sim.Board.ItemSeqAt(3, 3));
    }

    // 原测试：骑乘踩火先触发下马与无敌保护，无敌结束后再踩火才进气泡
    [Fact]
    public void 骑乘踩火先触发下马与无敌保护无敌结束后再踩火才进气泡() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(flameWindowMs: 3_000L, dismountInvulnMs: 1_500L, enableAutoOutcome: false));
        var (p0x, p0y) = Px(3, 1);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        var slot = sim.Slot(0)!;
        sim.ApplyItemToSlot(0, 36); // Tank
        var events = new List<string>();
        var sink = new TestBattleEventSink { OnActorDismounted = (slotId, posX, posY) => {
        events.Add($"dismount:{slotId}:{posX}:{posY}");
        }, OnActorTrapped = (slotId, posX, posY, attackerSlotId) => {
        events.Add($"trap:{slotId}:{posX}:{posY}");
        } };
        // 在脚下产生持续 3000ms 的火焰
        sim.Board.ExplodeAt(centerRow: slot.GridRow, centerCol: slot.GridCol, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.StepTrappedAndFlamePhase(sink);
        Assert.False(sim.IsRiding(0), "首次踩火必须先脱骑");
        Assert.False(slot.IsTrapped, "骑乘首次踩火不得直接进气泡");
        Assert.True(sim.IsRideAnimLocked(0), "脱骑后必须进入 1500ms 下马动画硬直 (m_nShipRideCount=-50)");
        Assert.Equal(new[] { $"dismount:0:{p0x}:{p0y}" }, events);
        // 1000ms 时仍在 1500ms 下马硬直与无敌期内：不得移动、不得放泡、不得发 UDP Move、不得再次被火困住
        var moveActions = new List<int>();
        var moveSink = new TestBattleEventSink { OnActorMoved = (slotId, posX, posY, action) => {
        moveActions.Add(action);
        } };
        sim.SyncClock(1_000L);
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: true);
        sim.StepSingleActorIntent(0, 33L, moveSink);
        Assert.Equal(p0x, slot.PosX);
        Assert.Equal(0, sim.ActiveBombCount);
        Assert.True(moveActions.Count == 0, "下马动画 1500ms 内不得发 UDP Move");
        sim.Board.ExplodeAt(centerRow: slot.GridRow, centerCol: slot.GridCol, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.StepTrappedAndFlamePhase(sink);
        Assert.False(slot.IsTrapped, "脱骑无敌期内不得再次被火困住");
        // 超过 1500ms 硬直与无敌期后：恢复步行段移动，且再踩火正常进气泡
        sim.SyncClock(1_600L);
        Assert.False(sim.IsRideAnimLocked(0));
        sim.SetIntent(0, BotMoveDirection.Right, placeBomb: false);
        sim.StepSingleActorIntent(0, 33L, moveSink);
        Assert.True(BotMoveDirection.IsWalkAction(moveActions.Last()));
        Assert.True(slot.PosX > p0x, "硬直结束后应恢复移动");
        sim.Board.ExplodeAt(centerRow: slot.GridRow, centerCol: slot.GridCol, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.StepTrappedAndFlamePhase(sink);
        Assert.True(slot.IsTrapped, "脱骑无敌结束后踩火应进气泡");
        Assert.Contains(events, it => it.StartsWith("trap:0:", StringComparison.Ordinal));
    }

    // 原测试：已骑乘 Bot 踩到第二个载具道具不换乘也不重触发上马硬直
    [Fact]
    public void 已骑乘Bot踩到第二个载具道具不换乘也不重触发上马硬直() {
        var sim = NewSim();
        var slot = sim.Slot(0)!;
        sim.ApplyItemToSlot(0, 25); // 飞艇 (cannotEatItem=true)，改用非飞艇载具测试地面拾取
        sim.SetRiding(0, riding: true, vehicleItemType: 36); // 坦克 (cannotEatItem=false)
        sim.Board.AddGroundItem(itemSeq: 905, row: slot.GridRow, col: slot.GridCol, itemType: 33, nowMs: sim.NowMs);
        sim.SetIntent(0, BotMoveDirection.None, placeBomb: false);
        sim.StepSingleActorIntent(0, 33L);
        Assert.Equal(36, sim.VehicleItemType(0));
        Assert.Equal(905, sim.Board.ItemSeqAt(slot.GridRow, slot.GridCol));
        Assert.False(sim.IsRideAnimLocked(0), "未发生新上马时不应触发上马硬直");
    }

    // 原测试：上马动画期间踩火仍可立即被炸下马并切换为 1500ms 下马硬直
    [Fact]
    public void 上马动画期间踩火仍可立即被炸下马并切换为1500ms下马硬直() {
        var sim = new BattleSimulation(width: 7, height: 7, config: new SimConfig(flameWindowMs: 3_000L, mountLockMs: 450L, dismountLockMs: 1_500L, dismountInvulnMs: 1_500L, enableAutoOutcome: false));
        var (p0x, p0y) = Px(3, 1);
        sim.Reset(
                    initialTiles: OpenGrid(),
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0, spawnPosX: p0x, spawnPosY: p0y) }
                );
        var slot = sim.Slot(0)!;
        sim.Board.AddGroundItem(itemSeq: 906, row: slot.GridRow, col: slot.GridCol, itemType: 36, nowMs: sim.NowMs);
        sim.StepSingleActorIntent(0, 33L);
        Assert.True(sim.IsRiding(0));
        Assert.True(sim.IsRideAnimLocked(0));
        Assert.Equal(0L, sim.ObservationView(0).SelfInvulnRemainingMs);
        // 200ms 时还在 450ms 上马硬直内，脚下起火 -> 必须立刻下马并转为 1500ms 下马硬直
        sim.SyncClock(200L);
        sim.Board.ExplodeAt(centerRow: slot.GridRow, centerCol: slot.GridCol, power: 1, nowMs: sim.NowMs, ownerSlotId: 0);
        sim.StepTrappedAndFlamePhase();
        Assert.False(sim.IsRiding(0));
        Assert.False(slot.IsTrapped);
        Assert.Equal(1_500L, sim.ObservationView(0).SelfRideAnimLockRemainingMs);
        Assert.Equal(1_500L, sim.ObservationView(0).SelfInvulnRemainingMs);
    }

    // 原测试：在线 Bot 骑乘、受击下马广播 op146 state=1 与真人 op112 action=0x10 下马同步
    [Fact]
    public void 在线Bot骑乘受击下马广播Op146State1与真人Op112Action0x10下马同步() {
        using var ctx = new BotRoomContext(userId: 98215, charName: "RideHost");
        var room = ctx.CreateNormalPvpRoom("Ride Sync Room");

        var botIntent = new BotBattleIntent(move: BotMoveDirection.Right, placeBomb: false);
        BotBrainRegistry.Register("test_ride_online", () => new ScriptedBrain("test_ride_online",
            _ => botIntent));
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_ride_online"))!.Value;
        ctx.Drain();

        var mapTpl = MapCatalog.ByName["Village10"];
        var mapId = MapCatalog.RefByName("Village10")!.MapId;
        var openPair = Enumerable.Range(0, mapTpl.Height)
            .SelectMany(r => Enumerable.Range(0, mapTpl.Width - 1).Select(c => (Row: r, Col: c)))
            .First(t => mapTpl.InitialTileAt(t.Row, t.Col).Walkable &&
                        mapTpl.InitialTileAt(t.Row, t.Col + 1).Walkable);
        var startPx = (openPair.Col * 40, openPair.Row * 40 + 39);
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, mapId, spawns);

        // 在 Bot 右侧一格放置坦克载具 (itemType = 36)
        ctx.OnGame(() => battle.Sim.Board.AddGroundItem(
            itemSeq: 701, row: openPair.Row, col: openPair.Col + 1, itemType: 36, nowMs: 1_000L));

        var sentActions = new List<int>();
        var runner = ctx.InstallRunner(battle, mapId, spawns, t0: 2_000L,
            sendMove: (_, _, _, _, action, _) => sentActions.Add(action));
        ctx.OnGame(() => battle.OnIntroFinished());

        // 1) 步行阶段发 22 (RIGHT)
        var curNowMs = 2_030L;
        ctx.Tick(runner, nowMs: curNowMs, dtMs: 30L);
        Assert.Equal(22, sentActions[^1]);

        // 2) 走过 (openPair.Row, openPair.Col + 1) 捡起坦克 -> op 143 下发，进入 450ms 上马硬直
        var mountedAtMs = -1L;
        while (curNowMs <= 3_000L) {
            curNowMs += 30L;
            ctx.Tick(runner, nowMs: curNowMs, dtMs: 30L);
            if (battle.Sim.IsRiding(botSlot)) {
                mountedAtMs = curNowMs;
                break;
            }
        }
        Assert.True(mountedAtMs > 0L, "在线 Bot 踩到坦克后必须置为骑乘态");
        Assert.True(battle.Sim.IsRideAnimLocked(botSlot), "刚上马时必须进入 450ms 上马动画硬直");

        // 450ms 上马硬直期间不得发 UDP Move
        var sentCountAtMount = sentActions.Count;
        while (curNowMs < mountedAtMs + 420L) {
            curNowMs += 30L;
            ctx.Tick(runner, nowMs: curNowMs, dtMs: 30L);
        }
        Assert.Equal(sentCountAtMount, sentActions.Count); // 上马硬直期间不得发送 UDP Move

        // 超过 450ms 后恢复移动 -> action 6 (4+2)
        curNowMs = mountedAtMs + 480L;
        ctx.Tick(runner, nowMs: curNowMs, dtMs: 30L);
        Assert.False(battle.Sim.IsRideAnimLocked(botSlot));
        Assert.Equal(6, sentActions[^1]); // 骑乘向右移动 UDP action 必须为 4+2=6

        // 停步待机 -> action 10 (8+2)
        botIntent = new BotBattleIntent(move: BotMoveDirection.None, placeBomb: false);
        curNowMs += 30L;
        ctx.Tick(runner, nowMs: curNowMs, dtMs: 30L);
        Assert.Equal(10, sentActions[^1]); // 骑乘向右待机 UDP action 必须为 8+2=10

        ctx.Drain();

        // 3) Bot 踩火 -> 广播 op 146 state=1 (下马) 而非 state=2 (气泡)，并锁定 1500ms 下马动画
        var botState = battle.SlotState(botSlot)!;
        var dismountAtMs = curNowMs + 30L;
        ctx.OnGame(() => battle.Sim.ExplodeAt(
            centerRow: botState.GridX, centerCol: botState.GridY, power: 1, nowMs: curNowMs));
        ctx.Tick(runner, nowMs: dismountAtMs, dtMs: 30L);
        Assert.False(battle.Sim.IsRiding(botSlot));
        Assert.False(botState.IsTrapped);
        Assert.True(battle.Sim.IsRideAnimLocked(botSlot), "下马后必须进入 1500ms 下马硬直");

        // 1500ms 下马动画期间不发 UDP Move，客户端不会出现原地播动画但 Bot 已跑走的不同步
        var sentCountAtDismount = sentActions.Count;
        ctx.Tick(runner, nowMs: dismountAtMs + 600L, dtMs: 30L);
        Assert.Equal(sentCountAtDismount, sentActions.Count); // 下马硬直 1500ms 内不得发送 UDP Move

        // 满 1500ms 后解锁，恢复步行待机动作 14 (12+2)
        ctx.Tick(runner, nowMs: dismountAtMs + 1_530L, dtMs: 30L);
        Assert.False(battle.Sim.IsRideAnimLocked(botSlot));
        Assert.Equal(14, sentActions[^1]); // 脱骑硬直结束后待机动作应回到 14

        var outPkts = ctx.Drain();
        var op146 = outPkts.OfType<SetBomberStatePacket>().FirstOrDefault();
        Assert.NotNull(op146); // Bot 骑乘受击必须广播 S→C op 146
        Assert.Equal(BomberState.Dismount, op146!.State); // op 146 state 必须为 1 (下马)
        Assert.Equal(botSlot, op146.SlotId);
        Assert.DoesNotContain(outPkts.OfType<SetBomberStatePacket>(),
            p => p.State == BomberState.Trapped);

        // 4) 真人骑乘后上报 C→S op 112 action=0x10 -> 同步下马并广播 op 146 state=1
        ctx.OnGame(() => battle.Sim.ApplyItemToSlot(0, 36));
        Assert.True(battle.Sim.IsRiding(0));
        ctx.Handle(new BomberActionHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberActionRequest>(w => {
                w.WriteByte(0x10);
                w.WriteUInt16(80);
                w.WriteUInt16(119);
            }));
        Assert.False(battle.Sim.IsRiding(0), "收到 op 112 action=0x10 后真人槽应退出骑乘态");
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
