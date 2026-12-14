// 移植自 BnbEmu test/kotlin/bnbemu/bot/MapItemGeneratorTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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

public sealed class MapItemGeneratorTest {
    // 原测试：ItemAttr findItemType and MapTemplate itemTable parse match CA_exe rules
    [Fact]
    public void ItemAttrFindItemTypeAndMapTemplateItemTableParseMatchCAExeRules() {
        Assert.Equal(0, BattleAttrCatalog.FindItemType("Item/ItemBomb"));
        Assert.Equal(0, BattleAttrCatalog.FindItemType("Bomb"));
        Assert.Equal(0, BattleAttrCatalog.FindItemType("Item/Bomb\u0000"));
        Assert.Equal(38, BattleAttrCatalog.FindItemType("LucciBronze\u0000"));
        Assert.Equal(-1, BattleAttrCatalog.FindItemType("Shark"));
        var village = MapCatalog.ByName["Village10"];
        Assert.Equal(100, village.ItemTable.ItemSpawnProb);
        Assert.Contains(village.ItemTable.WeightOverrides, it => it.ItemName == "Item/ItemBomb" && it.Count == 5500);
        var bonus01 = MapCatalog.ByName["Bonus01"];
        Assert.True(bonus01.ItemTable.FixedItems.Count > 0);
        Assert.True(bonus01.ItemTable.FixedItems.All(it => (it.Probability >= 1 && it.Probability <= 100)));
    }

    // 原测试：MapItemGenerator is deterministic and matches LCG sequence on Cemetery04
    [Fact]
    public void MapItemGeneratorIsDeterministicAndMatchesLCGSequenceOnCemetery04() {
        var cemetery = MapCatalog.ByName["Cemetery04"];
        var r1 = MapItemGenerator.Generate(cemetery, randomSeed: 0x7E022E6B);
        var r2 = MapItemGenerator.Generate(cemetery, randomSeed: 0x7E022E6B);
        Assert.Equal(r1.ItemTypeBySeq, r2.ItemTypeBySeq);
        Assert.True(r1.ItemTypeBySeq.Count > 0);
        Assert.True(r1.ItemTypeBySeq.ContainsKey(0), "首个道具的 itemSeq 必须从 0 起算");
        var sortedSeqs = r1.ItemTypeBySeq.Keys.OrderBy(x => x).ToList();
        Assert.Equal((Enumerable.Range(0, (sortedSeqs.Count) - (0))).ToList(), sortedSeqs);
        // 不同种子应产出不同分布
        var r3 = MapItemGenerator.Generate(cemetery, randomSeed: 0x12345678);
        Assert.NotEqual(r1.ItemTypeBySeq, r3.ItemTypeBySeq);
        // 新手频道 (channelGrade=1) 过滤骷髅/绿魔/飞艇/乌龟 {7,8,11,25,27,29}
        var novice = MapItemGenerator.Generate(cemetery, randomSeed: 0x7E022E6B, channelGrade: 1);
        var forbidden = new HashSet<int> { 7, 8, 11, 25, 27, 29 };
        Assert.True(!novice.ItemTypeBySeq.Values.Any(it => forbidden.Contains(it)));
    }

    // 原测试：empty-cell fixed items spawn at t0 and unknown fixed item aborts table like CA_exe
    [Fact]
    public void EmptyCellFixedItemsSpawnAtT0AndUnknownFixedItemAbortsTableLikeCAExe() {
        var bonus01 = MapCatalog.ByName["Bonus01"];
        var pre = MapItemGenerator.Generate(bonus01, randomSeed: 42);
        Assert.True(pre.InitialGroundItems.Count > 0, "Bonus01 开局空地上应预生成固定宝箱/金币道具");
        var board = SimBoard.FromMapTemplate(bonus01, precomputedItems: pre);
        foreach (var entry in pre.InitialGroundItems) {
            Assert.Equal(entry.ItemSeq, board.ItemSeqAt(entry.Row, entry.Col));
            Assert.Equal(entry.ItemType, board.ItemTypeAt(entry.Row, entry.Col));
        }
        // Aqua01 的定点列表包含 ItemAttr 不认识的 "Shark"，对齐 CA.exe sub_65F184 遇到 -1 直接清空定点表
        var aqua01 = MapCatalog.ByName["Aqua01"];
        var aquaPre = MapItemGenerator.Generate(aqua01, randomSeed: 42);
        Assert.True(aquaPre.InitialGroundItems.Count == 0);
    }

    // 原测试：practice mode excludes QuestionMark 134
    [Fact]
    public void PracticeModeExcludesQuestionMark134() {
        var tpl = new MapTemplate(Name: "TestPracticeExclude", ThemeName: "Theme/Test", Header: new MapHeader(1000, 2, 1, 3, 1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Spawns: new[] { new MapCell(0, 0), new MapCell(0, 2) }, InitialTiles: new[] { new InitialCellTile(TileKind.Empty, 0, -1), new InitialCellTile(TileKind.Box, 1, 308), new InitialCellTile(TileKind.Empty, 0, -1) }, ItemTable: new MapItemTable(ItemSpawnProb: 100, WeightOverrides: new[] { new MapItemWeightOverride("QuestionMark", 32767) }));
        // 仅放 1 个 QuestionMark 条目并填满池：普通模式必出 134，练习模式必被剔除为空
        var qSpec = BattleAttrCatalog.ItemSpecs.Where(it => it.ItemType == 134).ToList();
        var normalRes = MapItemGenerator.Generate(tpl, randomSeed: 1, isPracticeMode: false, itemSpecs: qSpec);
        var practiceRes = MapItemGenerator.Generate(tpl, randomSeed: 1, isPracticeMode: true, itemSpecs: qSpec);
        Assert.Equal(134, normalRes.CellHiddenItems[1]?.ItemType);
        Assert.Null(practiceRes.CellHiddenItems[1]);
    }

    // 原测试：headless bomb explosion breaks box, reveals precomputed item, and bot eats real itemType
    [Fact]
    public void HeadlessBombExplosionBreaksBoxRevealsPrecomputedItemAndBotEatsRealItemType() {
        // 构造一个带固定 100% 药水 (itemType=1, Fire) 的箱子，验证无真人时完整闭环
        var tpl = new MapTemplate(Name: "HeadlessItemMap", ThemeName: "Theme/Test", Header: new MapHeader(1000, 2, 1, 5, 1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Spawns: new[] { new MapCell(0, 0), new MapCell(0, 4) }, InitialTiles: new[] { new InitialCellTile(TileKind.Empty, 0, -1), new InitialCellTile(TileKind.Box, 1, 308), new InitialCellTile(TileKind.Empty, 0, -1), new InitialCellTile(TileKind.Empty, 0, -1), new InitialCellTile(TileKind.Empty, 0, -1) }, ItemTable: new MapItemTable(ItemSpawnProb: 100, FixedItems: new[] { new MapFixedItemSpawn("Item/ItemFire", Row: 0, Col: 1, Probability: 100) }));
        var pre = MapItemGenerator.Generate(tpl, randomSeed: 12345);
        var hidden = pre.CellHiddenItems[1];
        Assert.NotNull(hidden);
        Assert.Equal(0, hidden!.ItemSeq);
        Assert.Equal(1, hidden.ItemType);
        var board = SimBoard.FromMapTemplate(tpl, precomputedItems: pre);
        Assert.Equal(0, board.HiddenItemSeqAt(0, 1));
        Assert.Equal(1, board.HiddenItemTypeAt(0, 1));
        Assert.Equal(-1, board.ItemSeqAt(0, 1));
        // 无真人客户端，直接由服务端水泡引爆炸毁 (0,1) 箱子
        board.ExplodeAt(centerRow: 0, centerCol: 2, power: 1, nowMs: 1_000L);
        Assert.True(board.IsWalkable(0, 1), "爆炸后箱子格必须立即变为可通行");
        Assert.Equal(0, board.ItemSeqAt(0, 1));
        Assert.Equal(1, board.ItemTypeAt(0, 1));
        Assert.Equal(BattleItemCategory.Power, board.ItemCategoryAt(0, 1));
        // 若稍后有客户端补发 op 154 action=4 (含 itemSeq=0)，不得重复生成
        Assert.Equal(-2, board.OnClientReportedGroundItem(itemSeq: 0, row: 0, col: 1, nowMs: 1_020L));
    }

    // 原测试：headless BattleSession and Room bot eats item and broadcasts op143
    [Fact]
    public void HeadlessBattleSessionAndRoomBotEatsItemAndBroadcastsOp143() {
        BotBrainRegistry.Register("test_headless_eat", () => new ScriptedBrain("test_headless_eat",
            _ => new BotBattleIntent(move: BotMoveDirection.Right)));
        var slots = Enumerable.Range(0, 8).Select(idx => idx switch {
            0 => new BattleSlotInit(0, new BattleActor.ServerBot(900001, "test_headless_eat"), TeamId: 0),
            1 => new BattleSlotInit(1, new BattleActor.ServerBot(900002, "test_headless_eat"), TeamId: 1),
            _ => new BattleSlotInit(idx),
        }).ToArray();
        const int botSlot = 0;
        var sentEatPkts = new List<EatItemResultPacket>();
        using var ctx = new BotRoomContext(userId: 87230, charName: "ItemHost");
        var battle = new BattleSession(
            game: ctx.Game,
            mapId: 0,
            initialSlots: slots,
            broadcastAll: pkts => sentEatPkts.AddRange(pkts.OfType<EatItemResultPacket>()),
            resultSlotsProvider: () => Array.Empty<GameResultSlotSnapshot>());
        ctx.OnGame(() => battle.StopSimulation());
        var powerBefore = battle.Sim.Slot(botSlot)!.Stats.BombPower;
        ctx.OnGame(() => battle.Sim.Board.AddGroundItem(
            itemSeq: 0, row: 0, col: 1, itemType: 1, nowMs: 1_000L));
        var runner = ctx.InstallRunner(battle, mapId: 0,
            spawnPixels: new Dictionary<int, (int, int)> { [botSlot] = new MapCell(0, 0).ToBomberPixel() },
            t0: 1_000L,
            introFallbackTimeoutMs: 0L);
        for (var i = 0; i < 10; i++) {
            ctx.Tick(runner, nowMs: 1_000L + (i + 1) * 30L, dtMs: 30L);
        }

        Assert.Equal(powerBefore + 1, battle.Sim.Slot(botSlot)!.Stats.BombPower);
        var eat = Assert.Single(sentEatPkts);
        Assert.Equal(botSlot, eat.SlotId);
        Assert.Equal(0, eat.GridXOrItemId);
        Assert.Equal(1, eat.GridYOrItemType);
        Assert.Equal(0, eat.ItemSeq); // itemSeq=0
        Assert.Equal(1, eat.ItemType); // real itemType=1 (Fire), 不再是 -1/0

        // 另测完全无真人客户端的 Room.StartGame()：ServerBot-only 房间能独立预计算全图并支持 Bot 炸箱+吃道具
        var headlessRoom = new Room(ctx.Game) { SessionMode = 1, SessionType = 0 };
        var b0 = ctx.OnGame(() =>
            headlessRoom.AddServerBot(color: 0, bomber: 0, brainId: "test_headless_eat"))!.Value;
        var b1 = ctx.OnGame(() =>
            headlessRoom.AddServerBot(color: 3, bomber: 0, brainId: "test_headless_eat"))!.Value;
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];
        var headlessBattle = ctx.StartBattleStopped(headlessRoom, villageRef.MapId, randomSeed: 987654);
        var expectedVillage = MapItemGenerator.Generate(villageTpl, randomSeed: 987654);
        var targetCell = expectedVillage.CellHiddenItems.First(it => it is not null)!;
        Assert.Equal(targetCell.ItemSeq,
            headlessBattle.Sim.Board.HiddenItemSeqAt(targetCell.Row, targetCell.Col));
        Assert.Equal(targetCell.ItemType,
            headlessBattle.Sim.Board.HiddenItemTypeAt(targetCell.Row, targetCell.Col));
        // 找 targetCell 相邻可从空地或自身旁引爆的格炸开它（直接以大威力或相邻格引爆）
        var adjOpen = new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }
            .Select(d => (Row: targetCell.Row + d.Item1, Col: targetCell.Col + d.Item2))
            .Where(c => headlessBattle.Sim.Board.InBounds(c.Row, c.Col) &&
                        headlessBattle.Sim.Board.IsWalkable(c.Row, c.Col))
            .Select(c => ((int Row, int Col)?)c)
            .FirstOrDefault();
        if (adjOpen is { } adj) {
            ctx.OnGame(() => headlessBattle.Sim.ExplodeAt(adj.Row, adj.Col, power: 1, nowMs: 2_000L));
            Assert.Equal(targetCell.ItemSeq,
                headlessBattle.Sim.Board.ItemSeqAt(targetCell.Row, targetCell.Col));
            Assert.Equal(targetCell.ItemType,
                headlessBattle.Sim.Board.ItemTypeAt(targetCell.Row, targetCell.Col));
        }
        Assert.NotEqual(b0, b1);
    }

    // 原测试：movable box carries hidden item across pushes and durable box drops only on final hit
    [Fact]
    public void MovableBoxCarriesHiddenItemAcrossPushesAndDurableBoxDropsOnlyOnFinalHit() {
        var grid = new[] { new InitialCellTile(TileKind.MovableBox, Durability: 1, BlockTileId: 307), new InitialCellTile(TileKind.Empty, Durability: 0, BlockTileId: -1), new InitialCellTile(TileKind.Box, Durability: 2, BlockTileId: 310) };
        var hidden = new PrecomputedItemEntry?[] { new PrecomputedItemEntry(ItemSeq: 0, ItemType: 2, Row: 0, Col: 0), null, new PrecomputedItemEntry(ItemSeq: 1, ItemType: 3, Row: 0, Col: 2) }; // Roller in movable box
        var pre = new PrecomputedMapItems(InitialGroundItems: [], CellHiddenItems: hidden, ItemTypeBySeq: new Dictionary<int, int> { [0] = 2, [1] = 3 });
        var board = new SimBoard(width: 3, height: 1).Apply(it => it.Reset(grid, pre));
        // 1) 推动可移动箱子 (0,0) -> (0,1)，隐藏道具必须随箱移动
        board.OnBoxMoved(fromRow: 0, fromCol: 0, toRow: 0, toCol: 1);
        Assert.Equal(-1, board.HiddenItemSeqAt(0, 0));
        Assert.Equal(0, board.HiddenItemSeqAt(0, 1));
        Assert.Equal(2, board.HiddenItemTypeAt(0, 1));
        // 2) 从 (0,0) 引爆 power=1，恰好炸毁新位置 (0,1) 的可移动箱（不波及 (0,2)），爆出 itemType=2
        Assert.Equal(TileKind.MovableBox, board.TileKindAt(0, 1));
        board.ExplodeAt(centerRow: 0, centerCol: 0, power: 1, nowMs: 600L);
        Assert.True(board.IsWalkable(0, 1));
        Assert.Equal(0, board.ItemSeqAt(0, 1));
        Assert.Equal(2, board.ItemTypeAt(0, 1));
        // 3) 两次炸击 (0,2) 的 2 耐久箱：第 1 次仍阻挡，第 2 次炸毁爆出 itemType=3
        board.ExplodeAt(centerRow: 0, centerCol: 1, power: 1, nowMs: 700L);
        Assert.False(board.IsWalkable(0, 2), "2 耐久箱首次被炸后应仍存活");
        Assert.Equal(-1, board.ItemSeqAt(0, 2));
        board.ExplodeAt(centerRow: 0, centerCol: 1, power: 1, nowMs: 1_400L);
        Assert.True(board.IsWalkable(0, 2), "2 耐久箱第二次被炸后应销毁");
        Assert.Equal(1, board.ItemSeqAt(0, 2));
        Assert.Equal(3, board.ItemTypeAt(0, 2));
    }

    // 原测试：StartGameReq propagates op112 randomSeed to BattleSession and op154 resolves itemSeq 0
    [Fact]
    public void StartGameReqPropagatesOp112RandomSeedToBattleSessionAndOp154ResolvesItemSeq0() {
        var villageRef = MapCatalog.RefByName("Village10")!;
        var villageTpl = MapCatalog.ByName["Village10"];

        using var ctx = new BotRoomContext(userId: 87230, charName: "ItemHost");
        var room = ctx.CreateNormalPvpRoom("Seed Sync Room");
        room.MapId = villageRef.MapId;
        room.ThemeId = villageRef.ThemeId;
        ctx.OnGame(() => room.AddServerBot(color: 3));
        ctx.Drain();

        ctx.SendStartGame(mapId: villageRef.MapId, themeId: villageRef.ThemeId);

        var outPkts = ctx.Drain();
        var wireSeed = outPkts.OfType<GameStartMapInfoPacket>().Single().RandomSeed; // op 112
        var battle = room.Battle!;
        Assert.Equal(wireSeed, battle.RandomSeed); // op 112 下发给客户端的 randomSeed 必须与 BattleSession 预计算种子一致

        // 找第一个有预计算隐藏道具的箱子，验证 op 154 action=4 (含 itemSeq=0) 能还原出真实 itemType
        var expected = MapItemGenerator.Generate(villageTpl, randomSeed: wireSeed);
        var firstHidden = expected.CellHiddenItems.First(it => it is not null)!;
        ctx.OnGame(() => battle.StopSimulation());
        ctx.FlushGameThread();

        ctx.Handle(new BomberEventReportHandler(ctx.Game),
            BotRoomContext.ParseRequest<BomberEventReportRequest>(w => {
                w.WriteUInt16(0);
                w.WriteUInt16(4);
                w.WriteUInt16(0);
                w.WriteUInt16(1); // count=1
                w.WriteUInt16(firstHidden.ItemSeq);
                w.WriteUInt16(firstHidden.Col); // gridY = col
                w.WriteUInt16(firstHidden.Row); // gridX = row
                w.WriteByte(0); // flag = 0 (box)
            }));

        Assert.Equal(firstHidden.ItemSeq, battle.Sim.Board.ItemSeqAt(firstHidden.Row, firstHidden.Col));
        Assert.Equal(firstHidden.ItemType, battle.Sim.Board.ItemTypeAt(firstHidden.Row, firstHidden.Col));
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
