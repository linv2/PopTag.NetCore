// 移植自 BnbEmu test/kotlin/bnbemu/bot/BotWorldInteractionTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
// 装配对照：EmbeddedChannel+ClientSocket -> BotRoomContext；opcode 字节断言改为包实体字段断言。
// 原版 setUp 未关建房自动补位（默认 3 名 tactical Bot 与手工 Bot 共存）；此处前 5 例关自动补位做隔离、
// 断言不变，Patrit14 推箱例保留自动补 3 名 tactical Bot 的原场景。
using BnbEmu.Server.Data;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Handlers.Battle;
using BnbEmu.Server.Packets.Battle;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

public sealed class BotWorldInteractionTest
{
    // 原测试：bot walks smoothly through Village10 passable bush without getting blocked
    [Fact]
    public void BotWalksSmoothlyThroughVillage10PassableBushWithoutGettingBlocked()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];

        // 找一对紧邻的 (空地起点, 可穿行草丛目标) 及其移动方向（Village10 中 (0,6) 左侧是 (0,5) Herb00）
        var dirs = new[]
        {
            BotMoveDirection.Left, BotMoveDirection.Right,
            BotMoveDirection.Up, BotMoveDirection.Down,
        };
        var (openStart, bushTarget, moveDir) = Enumerable.Range(0, villageTpl.Height)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width)
                .SelectMany(c => dirs.Select(d =>
                    (From: new MapCell(r, c), To: new MapCell(r + d.Dy, c + d.Dx), Dir: d))))
            .First(t =>
                villageTpl.InitialTileAt(t.From.Row, t.From.Col).Kind == TileKind.Empty &&
                villageTpl.ContainsCell(t.To.Col, t.To.Row) &&
                villageTpl.InitialTileAt(t.To.Row, t.To.Col).Kind == TileKind.PassableHide);

        BotBrainRegistry.Register("test_walk_bush", () => new ScriptedBrain("test_walk_bush",
            _ => new BotBattleIntent(move: moveDir)));

        using var ctx = new BotRoomContext(userId: 87220, charName: "WorldHost");
        var room = ctx.CreateNormalPvpRoom("World Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_walk_bush"))!.Value;
        ctx.Drain();

        var startPx = openStart.ToBomberPixel();
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, villageRef.MapId, spawns);
        var runner = ctx.InstallRunner(battle, villageRef.MapId, spawns, t0: 1_000L);
        ctx.OnGame(() => battle.OnIntroFinished());

        // 推进 12 帧（约 48px > 40px），Bot 必须顺利踏入相邻草丛格
        for (var i = 0; i < 12; i++)
        {
            ctx.Tick(runner, nowMs: 1_000L + (i + 1) * 30L, dtMs: 30L);
        }

        var botState = battle.SlotState(botSlot)!;
        Assert.Equal(bushTarget.Row, botState.GridX);
        Assert.Equal(bushTarget.Col, botState.GridY); // Bot 必须能穿入草丛格而非被当成实体墙挡住
    }

    // 原测试：wall blocks water flame so bot behind wall is not trapped
    [Fact]
    public void WallBlocksWaterFlameSoBotBehindWallIsNotTrapped()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];

        // 找水平三连格：[可通行水泡格, 墙/箱阻挡格, 可通行 Bot 格]
        var (row, bombCol, botCol) = Enumerable.Range(0, villageTpl.Height)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width - 2)
                .Select(c => (Row: r, BombCol: c, BotCol: c + 2)))
            .First(t =>
                villageTpl.InitialTileAt(t.Row, t.BombCol).Walkable &&
                villageTpl.InitialTileAt(t.Row, t.BombCol + 1).BlocksFlame &&
                villageTpl.InitialTileAt(t.Row, t.BotCol).Walkable);

        BotBrainRegistry.Register("test_stand_still", () => new ScriptedBrain("test_stand_still",
            _ => new BotBattleIntent()));

        using var ctx = new BotRoomContext(userId: 87220, charName: "WorldHost");
        var room = ctx.CreateNormalPvpRoom("World Test");
        var botSlot = ctx.OnGame(() => room.AddServerBot(color: 3, brainId: "test_stand_still"))!.Value;
        ctx.Drain();

        var botPx = new MapCell(row, botCol).ToBomberPixel();
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = botPx };
        var battle = ctx.StartBattleStopped(room, villageRef.MapId, spawns);
        var runner = ctx.InstallRunner(battle, villageRef.MapId, spawns, t0: 2_000L);
        ctx.OnGame(() => battle.OnIntroFinished());

        // 墙左侧 2 格处引爆威力 5 的水泡：无墙时必中，有墙时必须被挡住
        ctx.OnGame(() => battle.Sim.ExplodeAt(
            centerRow: row, centerCol: bombCol, power: 5, nowMs: 2_030L));
        ctx.Tick(runner, nowMs: 2_060L, dtMs: 30L);

        var botState = battle.SlotState(botSlot)!;
        Assert.False(botState.IsTrapped, "墙体/方块另一侧的 Bot 不得被隔墙水柱困住");
        Assert.DoesNotContain(ctx.Drain(), p => p is SetBomberStatePacket); // 无 op 146
    }

    // 原测试：bot picks up ground item, broadcasts op143 and grows bomb power and speed
    [Fact]
    public void BotPicksUpGroundItemBroadcastsOp143AndGrowsBombPowerAndSpeed()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];

        var openPair = Enumerable.Range(0, villageTpl.Height)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width - 1).Select(c => new MapCell(r, c)))
            .First(c =>
                villageTpl.InitialTileAt(c.Row, c.Col).Walkable &&
                villageTpl.InitialTileAt(c.Row, c.Col + 1).Walkable);

        var observedItemsCount = 0;
        var sawItem = false;
        BotBrainRegistry.Register("test_eat_item", () => new ScriptedBrain("test_eat_item", obs =>
        {
            observedItemsCount = obs.GroundItemCount;
            sawItem |= observedItemsCount > 0;
            return new BotBattleIntent(move: BotMoveDirection.Right);
        }));

        using var ctx = new BotRoomContext(userId: 87220, charName: "WorldHost");
        var room = ctx.CreateNormalPvpRoom("World Test");
        var botSlot = ctx.OnGame(() =>
            room.AddServerBot(color: 3, bomber: 0, brainId: "test_eat_item"))!.Value;
        ctx.Drain();

        var startPx = openPair.ToBomberPixel();
        var spawns = new Dictionary<int, (int, int)> { [botSlot] = startPx };
        var battle = ctx.StartBattleStopped(room, villageRef.MapId, spawns);

        // 在 Bot 右侧一格放置一颗药水道具 (itemType = 1 -> Item/ItemFire, power +1)
        ctx.OnGame(() => battle.Sim.Board.AddGroundItem(
            itemSeq: 601, row: openPair.Row, col: openPair.Col + 1, itemType: 1, nowMs: 1_000L));
        var powerBefore = battle.Sim.Slot(botSlot)!.Stats.BombPower;

        var runner = ctx.InstallRunner(battle, villageRef.MapId, spawns, t0: 2_000L);
        ctx.OnGame(() => battle.OnIntroFinished());

        for (var i = 0; i < 10; i++)
        {
            ctx.Tick(runner, nowMs: 2_000L + (i + 1) * 30L, dtMs: 30L);
        }

        Assert.Equal(powerBefore + 1, battle.Sim.Slot(botSlot)!.Stats.BombPower); // Bot 吃到药水后威力应 +1
        Assert.Equal(-1, battle.Sim.Board.ItemSeqAt(openPair.Row, openPair.Col + 1)); // 道具被吃掉后应从世界模型移除
        var eatPkts = ctx.Drain().OfType<EatItemResultPacket>().ToArray(); // op 143
        var eat = Assert.Single(eatPkts); // Bot 拾取道具必须广播 S→C op 143 EatItemResult
        Assert.Equal(botSlot, eat.SlotId);
        Assert.Equal(openPair.Row, eat.GridXOrItemId);
        Assert.Equal(openPair.Col + 1, eat.GridYOrItemType);
        Assert.Equal(601, eat.ItemSeq);
        Assert.Equal(1, eat.ItemType);
        // 验证 AI 观测确实曾看见过地面道具（吃掉前 > 0，吃掉后 == 0）
        Assert.True(sawItem, "AI 观测应在吃掉前看见地面道具");
        Assert.Equal(0, observedItemsCount);
    }

    // 原测试：ally bot rescues trapped human and enemy bot kills trapped human
    [Fact]
    public void AllyBotRescuesTrappedHumanAndEnemyBotKillsTrappedHuman()
    {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];
        var openCell = Enumerable.Range(0, villageTpl.Height)
            .SelectMany(r => Enumerable.Range(0, villageTpl.Width).Select(c => new MapCell(r, c)))
            .First(c => villageTpl.InitialTileAt(c.Row, c.Col).Walkable);
        var px = openCell.ToBomberPixel();

        BotBrainRegistry.Register("test_static_touch", () => new ScriptedBrain("test_static_touch",
            _ => new BotBattleIntent()));

        // 场景 A：同队 Bot 碰触受困真人 -> 广播 op 146 state=3 救起
        using (var ctxA = new BotRoomContext(userId: 87220, charName: "WorldHost"))
        {
            var roomA = ctxA.CreateNormalPvpRoom("World Test");
            var allySlot = ctxA.OnGame(() =>
                roomA.AddServerBot(color: 0, brainId: "test_static_touch"))!.Value;
            ctxA.OnGame(() => roomA.AddServerBot(color: 3, brainId: "test_static_touch"));
            ctxA.Drain();

            var spawnsA = new Dictionary<int, (int, int)>
            {
                [0] = px,
                [allySlot] = (px.X + 8, px.Y),
            };
            var battleA = ctxA.StartBattleStopped(roomA, villageRef.MapId, spawnsA);
            var runnerA = ctxA.InstallRunner(battleA, villageRef.MapId, spawnsA, t0: 1_000L);
            ctxA.OnGame(() => battleA.OnIntroFinished());

            // 模拟客户端上报真人受困 (op 154 action=2)
            ctxA.Handle(new BomberEventReportHandler(ctxA.Game),
                BotRoomContext.ParseRequest<BomberEventReportRequest>(w =>
                {
                    w.WriteUInt16(0);
                    w.WriteUInt16(2);
                }));
            Assert.True(battleA.SlotState(0)!.IsTrapped);

            ctxA.Tick(runnerA, nowMs: 1_030L, dtMs: 30L);
            Assert.False(battleA.SlotState(0)!.IsTrapped, "同队 Bot 靠近应救起受困真人");
            var savePkt = ctxA.Drain().OfType<SetBomberStatePacket>().FirstOrDefault();
            Assert.NotNull(savePkt); // 救起真人应广播 S→C op 146 state=3
            Assert.Equal(0, savePkt!.SlotId);
            Assert.Equal(BomberState.Saved, savePkt.State);
        }

        // 场景 B：敌方 Bot 碰触受困真人 -> 破泡击杀 (op 159 + op 146 state=5)
        using var ctxB = new BotRoomContext(userId: 87220, charName: "WorldHost");
        var roomB = ctxB.CreateNormalPvpRoom("World Test");
        var enemySlot = ctxB.OnGame(() =>
            roomB.AddServerBot(color: 3, brainId: "test_static_touch"))!.Value;
        ctxB.Drain();

        var spawnsB = new Dictionary<int, (int, int)>
        {
            [0] = px,
            [enemySlot] = (px.X + 8, px.Y),
        };
        var battleB = ctxB.StartBattleStopped(roomB, villageRef.MapId, spawnsB);
        var runnerB = ctxB.InstallRunner(battleB, villageRef.MapId, spawnsB, t0: 1_000L);
        ctxB.OnGame(() => battleB.OnIntroFinished());

        ctxB.Handle(new BomberEventReportHandler(ctxB.Game),
            BotRoomContext.ParseRequest<BomberEventReportRequest>(w =>
            {
                w.WriteUInt16(0);
                w.WriteUInt16(2);
            }));
        ctxB.Tick(runnerB, nowMs: 1_030L, dtMs: 30L);

        Assert.Equal(SlotMatchState.Dead, battleB.SlotState(0)!.MatchState); // 敌方 Bot 碰触受困真人应击杀
        var killPkts = ctxB.Drain();
        Assert.Contains(killPkts, p => p is BomberDiePacket); // op 159
        Assert.Contains(killPkts, p => p is BomberDeathListPacket); // op 146 state=5
    }

    // 原测试：op154 action0 does not trigger self needle while op112 self and couple needles synchronize rescue packets
    [Fact]
    public void Op154Action0DoesNotTriggerSelfNeedleWhileOp112SelfAndCoupleNeedlesSynchronizeRescuePackets()
    {
        using var ctx = new BotRoomContext(userId: 87220, charName: "WorldHost");
        var room = ctx.CreateNormalPvpRoom("World Test");
        var allySlot = ctx.OnGame(() => room.AddServerBot(color: 0))!.Value;
        ctx.OnGame(() => room.AddServerBot(color: 3));
        ctx.Drain();

        var battle = ctx.StartBattleStopped(room, mapId: 176);

        BomberEventReportRequest Action0Report() =>
            BotRoomContext.ParseRequest<BomberEventReportRequest>(w =>
            {
                w.WriteUInt16(0);
                w.WriteUInt16(0);
                w.WriteUInt16(0xFFFF); // prevItemId = -1
                w.WriteUInt16(0);
            });

        BomberActionRequest ItemUse(int itemType) =>
            BotRoomContext.ParseRequest<BomberActionRequest>(w =>
            {
                w.WriteByte(0x00);
                w.WriteUInt16(80);
                w.WriteUInt16(119);
                w.WriteByte(1);
                w.WriteByte(itemType);
                w.WriteByte(0);
            });

        // 0) 拾取飞镖等主动道具触发 op 154 action=0（上报旧槽位）：无论是否受困，绝不能发 op 146 state=12
        ctx.Handle(new BomberEventReportHandler(ctx.Game), Action0Report());
        Assert.DoesNotContain(ctx.Drain(), p => p is SetBomberStatePacket); // 未受困时 op 154 action=0 绝不可广播 op 146

        // 未受困时即使直接调 OnHumanSelfNeedle 或使用自救针消耗包也不广播 state=12
        ctx.OnGame(() => battle.OnHumanSelfNeedle(0));
        Assert.DoesNotContain(ctx.Drain(), p => p is SetBomberStatePacket); // 未受困时 OnHumanSelfNeedle 必须拦截

        ctx.OnGame(() => battle.OnHumanTrappedReport(0));
        Assert.True(battle.SlotState(0)!.IsTrapped);
        ctx.Handle(new BomberEventReportHandler(ctx.Game), Action0Report());
        Assert.True(battle.SlotState(0)!.IsTrapped, "op 154 action=0 绝不可误清受困态");
        Assert.DoesNotContain(ctx.Drain(), p => p is SetBomberStatePacket); // 受困时 op 154 action=0 也不可误发 op 146

        // 使用非针道具（如飞镖 action=21）的 op 112 action=0x00 也不触发脱困
        var dartItemType = BattleAttrCatalog.ItemSpecs.First(s => s.Action == 21).ItemType;
        ctx.Handle(new BomberActionHandler(ctx.Game), ItemUse(dartItemType));
        Assert.True(battle.SlotState(0)!.IsTrapped);
        Assert.DoesNotContain(ctx.Drain(), p => p is SetBomberStatePacket);

        // 1) 真人使用自救针 (op 112 action=0x00 + 针道具) -> 清受困态并广播 op 146 state=12
        var needleItemType = BattleAttrCatalog.ItemSpecs.First(s => s.Action == 23).ItemType;
        ctx.Handle(new BomberActionHandler(ctx.Game), ItemUse(needleItemType));
        Assert.False(battle.SlotState(0)!.IsTrapped);
        var selfNeedle = ctx.Drain().OfType<SetBomberStatePacket>().First();
        Assert.Equal(0, selfNeedle.SlotId);
        Assert.Equal(BomberState.Free, selfNeedle.State);

        // 2) 真人情侣针救队友 (op 112 action=0xB0) -> 广播 op 146 state=3
        ctx.OnGame(() => battle.TrapBotSlot(allySlot, x: 80, y: 119, nowMs: 1_000L));
        ctx.Drain();
        ctx.Handle(new BomberActionHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberActionRequest>(w =>
            {
                w.WriteByte(0xB0);
                w.WriteUInt16(80);
                w.WriteUInt16(119);
                w.WriteByte(allySlot);
                w.WriteUInt16(12);
            }));
        Assert.False(battle.SlotState(allySlot)!.IsTrapped);
        var couple = ctx.Drain().OfType<SetBomberStatePacket>().First();
        Assert.Equal(allySlot, couple.SlotId);
        Assert.Equal(BomberState.Saved, couple.State);
    }

    // 原测试：online bot on Patrit14 trapped spawn pushes movable box and broadcasts exact op142 MovableBoxMove
    [Fact]
    public void OnlineBotOnPatrit14TrappedSpawnPushesMovableBoxAndBroadcastsExactOp142MovableBoxMove()
    {
        var patritRef = MapCatalog.RefByName("Patrit14")!;
        var patritTpl = MapCatalog.ByName["Patrit14"];
        var spawn2 = patritTpl.Spawns[2]; // (7,10): 仅可推 (7,11)#18->(7,12) 或 (8,10)#20->(9,10)
        var spawn3 = patritTpl.Spawns[3]; // (7,4):  仅可推 (7,3)#17->(7,2) 或 (8,4)#19->(9,4)
        Assert.Equal(new MapCell(7, 10), spawn2);
        Assert.Equal(new MapCell(7, 4), spawn3);

        // 建房自动补足 slot 1/2/3 为 tactical Bot，正好落位 Patrit14 Spawn 1/2/3
        using var ctx = new BotRoomContext(autoBotCount: 3, userId: 87220, charName: "WorldHost");
        var room = ctx.CreateNormalPvpRoom("World Test");
        ctx.Drain();

        var spawnsBySlot = new Dictionary<int, (int, int)>
        {
            [0] = patritTpl.Spawns[0].ToBomberPixel(),
            [1] = patritTpl.Spawns[1].ToBomberPixel(),
            [2] = spawn2.ToBomberPixel(),
            [3] = spawn3.ToBomberPixel(),
        };
        var battle = ctx.StartBattleStopped(room, patritRef.MapId, spawnsBySlot);
        var runner = ctx.InstallRunner(battle, patritRef.MapId, spawnsBySlot, t0: 5_000L);
        ctx.OnGame(() => battle.OnIntroFinished());
        ctx.Drain();

        // 推进 25 帧 (750ms)：足够完成 180ms 推箱蓄力并迈入空出的箱位
        for (var i = 0; i < 25; i++)
        {
            ctx.Tick(runner, nowMs: 5_000L + (i + 1) * 30L, dtMs: 30L);
        }

        var pushes = ctx.Drain().OfType<MovableBoxMovePacket>().ToArray(); // op 142

        var p2 = pushes.FirstOrDefault(p => p.SlotId == 2);
        Assert.NotNull(p2); // Patrit14 Spawn 2 (slot 2) 必须广播 S→C op 142 MovableBoxMove
        var p2Ok = (p2!.BoxSeq == 18 && p2.GridX == 7 && p2.GridY == 11 && p2.TargetX == 7 && p2.TargetY == 12) ||
                   (p2.BoxSeq == 20 && p2.GridX == 8 && p2.GridY == 10 && p2.TargetX == 9 && p2.TargetY == 10);
        Assert.True(p2Ok, $"Spawn 2 op142 字段不符: {p2}");
        Assert.Equal(TileKind.MovableBox, battle.Sim.Board.TileKindAt(p2.TargetX, p2.TargetY));
        Assert.Equal(p2.BoxSeq, battle.Sim.Board.MovableBoxSeqAt(p2.TargetX, p2.TargetY));

        var p3 = pushes.FirstOrDefault(p => p.SlotId == 3);
        Assert.NotNull(p3); // Patrit14 Spawn 3 (slot 3) 必须广播 S→C op 142 MovableBoxMove
        var p3Ok = (p3!.BoxSeq == 17 && p3.GridX == 7 && p3.GridY == 3 && p3.TargetX == 7 && p3.TargetY == 2) ||
                   (p3.BoxSeq == 19 && p3.GridX == 8 && p3.GridY == 4 && p3.TargetX == 9 && p3.TargetY == 4);
        Assert.True(p3Ok, $"Spawn 3 op142 字段不符: {p3}");
        Assert.Equal(TileKind.MovableBox, battle.Sim.Board.TileKindAt(p3.TargetX, p3.TargetY));
        Assert.Equal(p3.BoxSeq, battle.Sim.Board.MovableBoxSeqAt(p3.TargetX, p3.TargetY));

        var s2 = battle.SlotState(2)!;
        var s3 = battle.SlotState(3)!;
        Assert.True(s2.GridX != spawn2.Row || s2.GridY != spawn2.Col, "Spawn 2 Bot 推箱后应走出 (7,10)");
        Assert.True(s3.GridX != spawn3.Row || s3.GridY != spawn3.Col, "Spawn 3 Bot 推箱后应走出 (7,4)");
    }
}
