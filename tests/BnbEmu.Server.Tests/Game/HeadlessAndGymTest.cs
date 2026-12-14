// 移植自 BnbEmu test/kotlin/bnbemu/headless/HeadlessAndGymTest.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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

//
// 高速无头进化评测 ([bnbemu.utils.headless.HeadlessMatchRunner]) 与强化学习环境 ([bnbemu.utils.headless.BattleGymEnv] / [bnbemu.utils.headless.VectorizedBattleEnv]) 测试与吞吐验证。
//
public sealed class HeadlessAndGymTest {
    // 原测试：HeadlessMatchRunner single and parallel batch execution are bit-identical and high-throughput
    [Fact]
    public void HeadlessMatchRunnerSingleAndParallelBatchExecutionAreBitIdenticalAndHighThroughput() {
        var villageTpl = MapCatalog.ByName["Village10"];
        var mapId = MapCatalog.RefByName("Village10")?.MapId ?? 0;
        var cfg = new SimConfig(matchTimeoutMs: 60_000L, gameOverDelayMs: 0L);
        var specs = (Enumerable.Range(1, (200) - (1) + 1)).Select(seed => new HeadlessMatchSpec(template: villageTpl, mapId: mapId, slots: new[] { new HeadlessSlotConfig(slotId: 0, teamId: 0, brainFactory: () => new DummyBotBrain()), new HeadlessSlotConfig(slotId: 1, teamId: 1, brainFactory: () => new DummyBotBrain()), new HeadlessSlotConfig(slotId: 2, teamId: 0, brainFactory: () => new DummyBotBrain()), new HeadlessSlotConfig(slotId: 3, teamId: 1, brainFactory: () => new DummyBotBrain()) }, seed: seed, config: cfg, tickStepMs: 33L, maxTicks: 2_000)).ToList();
        // 先验证单线程与多线程在相同种子下结果逐字段严格一致
        var sampleSpecs = specs.Take(16).ToList();
        var seq = HeadlessMatchRunner.RunBatch(sampleSpecs, parallelism: 1);
        var par = HeadlessMatchRunner.RunBatch(sampleSpecs, parallelism: 4);
        Assert.Equal(seq.Results, par.Results);
        Assert.Contains(seq.Results, it => it.SlotMetrics.Values.Sum(m => m.BombsPlaced) > 0);
        Assert.Contains(seq.Results, it => it.SlotMetrics.Values.Sum(m => m.BoxesDestroyed) > 0);
        // 200 局 4-Bot 真实 Village10 地图并发吞吐压测（脱离 Netty、无日志）
        var bench = HeadlessMatchRunner.RunBatch(specs, parallelism: Environment.ProcessorCount);
        Assert.Equal(200, bench.TotalMatches);
        Assert.True(bench.TotalTicks > 0L);
        Console.WriteLine($"[HeadlessBench] 200 matches (4v4 Village10) in {bench.WallTimeMs}ms | " +
                        string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} matches/s | {1:F0} ticks/s", bench.MatchesPerSec, bench.TicksPerSec));
        // 即便在普通 CI 环境下也应远快于实时（200 局应在数秒内跑完）
        Assert.True(bench.WallTimeMs < 15_000L, $"200 局无头仿真耗时过长: {bench.WallTimeMs}ms");
    }

    // 原测试：BattleGymEnv supports deterministic reset, frameSkip, reward shaping and zero-alloc feature encoding
    [Fact]
    public void BattleGymEnvSupportsDeterministicResetFrameSkipRewardShapingAndZeroAllocFeatureEncoding() {
        var env = BattleGymEnv.ForMapName(
                    mapName: "Village10",
                    slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0), new SimSlotSpec(slotId: 1, teamId: 1) },
                    controlledSlots: new[] { 0 },
                    scriptedBrainFactories: new Dictionary<int, Func<BotBrain>> { [1] = () => new DummyBotBrain() },
                    config: new SimConfig(matchTimeoutMs: 30_000L, gameOverDelayMs: 0L),
                    maxTicks: 1_000
                );
        var r0 = env.Reset(seed: 12345);
        Assert.False(r0.Done);
        Assert.Equal(0, r0.Ticks);
        var spatial = new float[BattleFeatureEncoder.SpatialSize(env.Height, env.Width)];
        var scalar = new float[BattleFeatureEncoder.ScalarDim];
        env.WriteAgentFeatures(agentIndex: 0, spatialOut: spatial, scalarOut: scalar);
        // 校验空间张量 self 通道 (channel 8) 恰好有 1 个位置为 1f，且与标量存活位一致
        var plane = env.Height * env.Width;
        var selfOnes = 0;
        var wallCount = 0;
        var boxCount = 0;
        for (int i = 0, iLimit = plane; i < iLimit; i++) {
            if (spatial[0 * plane + i] == 1f) wallCount++;
            if (spatial[1 * plane + i] == 1f) boxCount++;
            if (spatial[8 * plane + i] == 1f) selfOnes++;
        }
        Assert.Equal(1, selfOnes);
        Assert.True(wallCount > 0 && boxCount > 0, "Village10 空间张量应包含墙体与可破坏箱子");
        Assert.Equal(1f, scalar[7]);
        Assert.Equal(0f, scalar[8]);
        // 放一颗水泡并推进 frameSkip=4
        var placeBombAction = BattleActionSpace.Encode(BotMoveDirection.None, placeBomb: true);
        var step1 = env.Step(new[] { placeBombAction }, frameSkip: 4);
        Assert.Equal(4, step1.Ticks);
        Assert.Equal(1, env.Sim.ActiveBombCountForSlot(0));
        // 验证特征编码器已反映活跃水泡与危险图通道
        env.WriteAgentFeatures(agentIndex: 0, spatialOut: spatial, scalarOut: scalar);
        var bombCells = 0;
        var dangerCells = 0;
        for (int i = 0, iLimit = plane; i < iLimit; i++) {
            if (spatial[4 * plane + i] > 0f) bombCells++;
            if (spatial[5 * plane + i] > 0f) dangerCells++;
        }
        Assert.True(bombCells >= 1, "放泡后 BOMB 通道应有标记");
        Assert.True(dangerCells >= 1, "放泡后 DANGER 通道应有标记");
        // 持续推进直到回合结束或截断，并验证相同种子 reset 的确定性
        var idle = new[] { BattleActionSpace.Encode(BotMoveDirection.None, placeBomb: false) };
        var last = step1;
        while (!last.Done) {
            last = env.Step(idle, frameSkip: 4);
        }
        Assert.True(last.Done);
        var endTicksFirst = last.Ticks;
        var endOutcomeFirst = last.Outcome;
        env.Reset(seed: 12345);
        last = env.Step(new[] { placeBombAction }, frameSkip: 4);
        while (!last.Done) {
            last = env.Step(idle, frameSkip: 4);
        }
        Assert.Equal(endTicksFirst, last.Ticks);
        Assert.Equal(endOutcomeFirst, last.Outcome);
    }

    // 原测试：VectorizedBattleEnv steps multiple parallel envs with autoReset and batched tensor output
    [Fact]
    public void VectorizedBattleEnvStepsMultipleParallelEnvsWithAutoResetAndBatchedTensorOutput() {
        var envs = (Enumerable.Range(0, (8) - (0))).Select(it => BattleGymEnv.ForMapName(
                        mapName: "Village10",
                        slotSpecs: new[] { new SimSlotSpec(slotId: 0, teamId: 0), new SimSlotSpec(slotId: 1, teamId: 1) },
                        controlledSlots: new[] { 0, 1 },
                        config: new SimConfig(matchTimeoutMs: 5_000L, gameOverDelayMs: 0L),
                        maxTicks: 200
                    )).ToList();
        using var vec = new VectorizedBattleEnv(envs, parallelism: 4);
        {
            vec.ResetAll(baseSeed: 100);
            var spatialBatch = new float[vec.NumEnvs * BattleFeatureEncoder.SpatialSize(vec.Rows, vec.Cols)];
            var scalarBatch = new float[vec.NumEnvs * BattleFeatureEncoder.ScalarDim];
            var actions = Enumerable.Range(0, vec.NumEnvs).Select(it => new[] { BattleActionSpace.Encode(BotMoveDirection.Right, true), 0 }).ToArray();
            var anyDoneObserved = false;
            for (var repeatIndex = 0; repeatIndex < 60; repeatIndex++) {
                vec.WriteBatchFeatures(agentIndex: 0, spatialBatchOut: spatialBatch, scalarBatchOut: scalarBatch);
                vec.StepBatch(actions, frameSkip: 4, autoReset: true);
                if (vec.DonesBuf.Any(it => it)) anyDoneObserved = true;
            }
            Assert.True(anyDoneObserved, "5s 超时设置下 60×4 帧内应至少触发一次回合结束与 autoReset");
            // autoReset 生效后，环境应已回到 RUNNING 态继续运行
            Assert.True(vec.Envs.All(it => !it.Done), "autoReset=true 应自动重置已结束的子环境");
        }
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
