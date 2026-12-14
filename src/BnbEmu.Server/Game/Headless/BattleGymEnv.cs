// 移植自 BnbEmu main/kotlin/bnbemu/utils/headless/BattleGymEnv.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Headless;

//
// 离散动作编解码器（`ACTION_SPACE_SIZE = 10` = 5 移动方向 × {不放泡, 放泡}）。
//
public static class BattleActionSpace {
    public const int ActionSpaceSize = 10;

    private static readonly BotMoveDirection[] _dirs = BotMoveDirection.Entries.ToArray();

    public static BotMoveDirection DecodeMove(int action) {
        var a = Math.Clamp(action, 0, ActionSpaceSize - 1);
        return _dirs[a % 5];
    }

    public static bool DecodePlaceBomb(int action) {
        var a = Math.Clamp(action, 0, ActionSpaceSize - 1);
        return a >= 5;
    }

    public static int Encode(BotMoveDirection move, bool placeBomb) => move.Ordinal + (placeBomb ? 5 : 0);
}

// 强化学习每步奖励塑造权重（支持稀疏终局奖励或稠密过程奖励）。
public sealed class RewardWeights {
    public float WinReward { get; }

    public float LoseReward { get; }

    public float DrawReward { get; }

    public float KillReward { get; }

    public float DeathPenalty { get; }

    public float TrapInflictedReward { get; }

    public float TrapSufferedPenalty { get; }

    public float RescueReward { get; }

    public float BoxDestroyedReward { get; }

    public float ItemPickedReward { get; }

    public float StepPenalty { get; }

    public RewardWeights(float winReward = 1.0f, float loseReward = -1.0f, float drawReward = 0.0f, float killReward = 0.5f, float deathPenalty = -0.5f, float trapInflictedReward = 0.2f, float trapSufferedPenalty = -0.2f, float rescueReward = 0.15f, float boxDestroyedReward = 0.02f, float itemPickedReward = 0.05f, float stepPenalty = -0.0005f) {
        WinReward = winReward;
        LoseReward = loseReward;
        DrawReward = drawReward;
        KillReward = killReward;
        DeathPenalty = deathPenalty;
        TrapInflictedReward = trapInflictedReward;
        TrapSufferedPenalty = trapSufferedPenalty;
        RescueReward = rescueReward;
        BoxDestroyedReward = boxDestroyedReward;
        ItemPickedReward = itemPickedReward;
        StepPenalty = stepPenalty;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public RewardWeights Copy(float? winReward = null, float? loseReward = null, float? drawReward = null, float? killReward = null, float? deathPenalty = null, float? trapInflictedReward = null, float? trapSufferedPenalty = null, float? rescueReward = null, float? boxDestroyedReward = null, float? itemPickedReward = null, float? stepPenalty = null) => new RewardWeights(winReward: winReward ?? WinReward, loseReward: loseReward ?? LoseReward, drawReward: drawReward ?? DrawReward, killReward: killReward ?? KillReward, deathPenalty: deathPenalty ?? DeathPenalty, trapInflictedReward: trapInflictedReward ?? TrapInflictedReward, trapSufferedPenalty: trapSufferedPenalty ?? TrapSufferedPenalty, rescueReward: rescueReward ?? RescueReward, boxDestroyedReward: boxDestroyedReward ?? BoxDestroyedReward, itemPickedReward: itemPickedReward ?? ItemPickedReward, stepPenalty: stepPenalty ?? StepPenalty);

    public override bool Equals(object? obj) => obj is RewardWeights other && EqualityComparer<float>.Default.Equals(WinReward, other.WinReward) && EqualityComparer<float>.Default.Equals(LoseReward, other.LoseReward) && EqualityComparer<float>.Default.Equals(DrawReward, other.DrawReward) && EqualityComparer<float>.Default.Equals(KillReward, other.KillReward) && EqualityComparer<float>.Default.Equals(DeathPenalty, other.DeathPenalty) && EqualityComparer<float>.Default.Equals(TrapInflictedReward, other.TrapInflictedReward) && EqualityComparer<float>.Default.Equals(TrapSufferedPenalty, other.TrapSufferedPenalty) && EqualityComparer<float>.Default.Equals(RescueReward, other.RescueReward) && EqualityComparer<float>.Default.Equals(BoxDestroyedReward, other.BoxDestroyedReward) && EqualityComparer<float>.Default.Equals(ItemPickedReward, other.ItemPickedReward) && EqualityComparer<float>.Default.Equals(StepPenalty, other.StepPenalty);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(WinReward);
            hash.Add(LoseReward);
            hash.Add(DrawReward);
            hash.Add(KillReward);
            hash.Add(DeathPenalty);
            hash.Add(TrapInflictedReward);
            hash.Add(TrapSufferedPenalty);
            hash.Add(RescueReward);
            hash.Add(BoxDestroyedReward);
            hash.Add(ItemPickedReward);
            hash.Add(StepPenalty);
            return hash.ToHashCode();
        }

    public override string ToString() => $"RewardWeights(winReward={WinReward}, loseReward={LoseReward}, drawReward={DrawReward}, killReward={KillReward}, deathPenalty={DeathPenalty}, trapInflictedReward={TrapInflictedReward}, trapSufferedPenalty={TrapSufferedPenalty}, rescueReward={RescueReward}, boxDestroyedReward={BoxDestroyedReward}, itemPickedReward={ItemPickedReward}, stepPenalty={StepPenalty})";
}

public static class BattleFeatureEncoder {
    public const int SpatialChannels = 14;

    public const int ScalarDim = 12;

    public static int SpatialSize(int rows, int cols) => SpatialChannels * rows * cols;

    public static void EncodeSpatial(BattleObservationView view, float[] output, int offset = 0, float bombFuseMs = 2_800f) {
        var rows = view.BoardRows;
        var cols = view.BoardCols;
        var plane = rows * cols;
        var total = SpatialChannels * plane;
        Array.Fill(output, 0f, offset, (offset + total) - (offset));
        var selfSlot = view.SelfSlotId;
        var selfTeam = view.SelfTeamId;
        var invFuse = 1f / Math.Max(bombFuseMs, 1f);
        for (int r = 0, rLimit = rows; r < rLimit; r++) {
            var rowOff = r * cols;
            for (int c = 0, cLimit = cols; c < cLimit; c++) {
                var cell = rowOff + c;
                var whenSubject = view.TileKindAt(r, c);
                if (whenSubject == TileKind.Wall) {
                    output[offset + 0 * plane + cell] = 1f;
                }
                else if (whenSubject == TileKind.Box) {
                    output[offset + 1 * plane + cell] = 1f;
                }
                else if (whenSubject == TileKind.MovableBox) {
                    output[offset + 2 * plane + cell] = 1f;
                }
                else if (whenSubject == TileKind.PassableHide) {
                    output[offset + 3 * plane + cell] = 1f;
                }
                else if (whenSubject == TileKind.BarbedWire) {
                    output[offset + 12 * plane + cell] = 1f;
                }
                else if (whenSubject == TileKind.Empty) {
                    ;
                }
                if (view.HasBombAt(r, c)) {
                    output[offset + 4 * plane + cell] = 1f;
                }
                var danger = view.DangerAt(r, c);
                if (danger == 0) {
                    output[offset + 5 * plane + cell] = 1f;
                    output[offset + 6 * plane + cell] = 1f;
                } else if (danger > 0) {
                    output[offset + 5 * plane + cell] = Math.Clamp((1f - danger * invFuse), 0.05f, 1f);
                }
                if (view.HasItemAt(r, c)) {
                    output[offset + 7 * plane + cell] = 1f;
                }
                if (view.IsPinTileAt(r, c)) {
                    output[offset + 13 * plane + cell] = 1f;
                }
            }
        }
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (!view.SlotHasSeat(s) || !view.SlotIsAlive(s)) continue;
            var r = view.SlotGridRow(s);
            var c = view.SlotGridCol(s);
            if (!view.InBounds(r, c)) continue;
            var cell = r * cols + c;
            if (s == selfSlot) {
                output[offset + 8 * plane + cell] = 1f;
            }
            else if (view.SlotTeamId(s) == selfTeam) {
                output[offset + 9 * plane + cell] = 1f;
            }
            else {
                output[offset + 10 * plane + cell] = 1f;
            }
            if (view.SlotIsTrapped(s)) {
                output[offset + 11 * plane + cell] = 1f;
            }
        }
    }

    public static void EncodeScalars(BattleObservationView view, float[] output, int offset = 0, float matchTimeoutMs = 180_000f) {
        var maxX = Math.Max((float)((view.BoardCols * SimConfig.CellPx)), 1f);
        var maxY = Math.Max((float)((view.BoardRows * SimConfig.CellPx)), 1f);
        var selfTeam = view.SelfTeamId;
        var aliveAllies = 0;
        var aliveEnemies = 0;
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (!view.SlotHasSeat(s) || !view.SlotIsAlive(s)) continue;
            if (view.SlotTeamId(s) == selfTeam) aliveAllies++; else aliveEnemies++;
        }
        var cap = view.SelfBombCapacity;
        var active = view.SelfActiveBombs;
        output[offset + 0] = view.SelfPosX / maxX;
        output[offset + 1] = view.SelfPosY / maxY;
        output[offset + 2] = cap / 10f;
        output[offset + 3] = active / 10f;
        output[offset + 4] = Math.Max((cap - active), 0) / 10f;
        output[offset + 5] = view.SelfBombPower / 10f;
        output[offset + 6] = view.SelfSpeedPxPerSec / 240f;
        output[offset + 7] = (view.SelfIsAlive ? 1f : 0f);
        output[offset + 8] = (view.SelfIsTrapped ? 1f : 0f);
        output[offset + 9] = Math.Clamp((view.ElapsedMs / Math.Max(matchTimeoutMs, 1f)), 0f, 1f);
        output[offset + 10] = aliveAllies / 4f;
        output[offset + 11] = aliveEnemies / 4f;
    }
}

// 单个 RL 环境步进返回值（复用内部 `rewards` 数组，高频采样低分配）。
public sealed class GymStepResult {
    public bool Done { get; }

    public bool Truncated { get; }

    public SimMatchOutcome? Outcome { get; }

    public int Ticks { get; }

    public long ElapsedMs { get; }

    public float[] Rewards { get; }

    public GymStepResult(bool done, bool truncated, SimMatchOutcome? outcome, int ticks, long elapsedMs, float[] rewards) {
        Done = done;
        Truncated = truncated;
        Outcome = outcome;
        Ticks = ticks;
        ElapsedMs = elapsedMs;
        Rewards = rewards;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public GymStepResult Copy(bool? done = null, bool? truncated = null, SimMatchOutcome? outcome = null, int? ticks = null, long? elapsedMs = null, float[]? rewards = null) => new GymStepResult(done: done ?? Done, truncated: truncated ?? Truncated, outcome: outcome ?? Outcome, ticks: ticks ?? Ticks, elapsedMs: elapsedMs ?? ElapsedMs, rewards: rewards ?? Rewards);

    public override bool Equals(object? obj) => obj is GymStepResult other && EqualityComparer<bool>.Default.Equals(Done, other.Done) && EqualityComparer<bool>.Default.Equals(Truncated, other.Truncated) && EqualityComparer<SimMatchOutcome?>.Default.Equals(Outcome, other.Outcome) && EqualityComparer<int>.Default.Equals(Ticks, other.Ticks) && EqualityComparer<long>.Default.Equals(ElapsedMs, other.ElapsedMs) && (Rewards is null ? other.Rewards is null : other.Rewards is not null && Rewards.SequenceEqual(other.Rewards));

    public override int GetHashCode() => HashCode.Combine(Done, Truncated, Outcome, Ticks, ElapsedMs, Rewards);

    public override string ToString() => $"GymStepResult(done={Done}, truncated={Truncated}, outcome={Outcome}, ticks={Ticks}, elapsedMs={ElapsedMs}, rewards={Rewards})";
}

public sealed class BattleGymEnv {
    private readonly MapTemplate? _template;

    public int MapId { get; }

    public IReadOnlyList<SimSlotSpec> SlotSpecs { get; }

    // 由外部 RL Agent 控制动作的槽位列表（与 `step(actions)` 下标一一对应）。

    public int[] ControlledSlots { get; }

    // 非外部控制槽位的内置脚本大脑工厂（例如单 Agent 对抗内置进化 Bot）。

    private readonly IReadOnlyDictionary<int, Func<BotBrain>> _scriptedBrainFactories;

    public SimConfig Config { get; }

    public RewardWeights RewardWeights { get; }

    public long TickStepMs { get; }

    public int MaxTicks { get; }

    private readonly int _channelGrade;

    private readonly bool _isPracticeMode;

    public BattleGymEnv(MapTemplate? template, int mapId, IReadOnlyList<SimSlotSpec> slotSpecs, int[] controlledSlots, IReadOnlyDictionary<int, Func<BotBrain>>? scriptedBrainFactories = null, SimConfig? config = null, RewardWeights? rewardWeights = null, long tickStepMs = SimConfig.DefaultTickMs, int maxTicks = 6_000, int channelGrade = 0, bool isPracticeMode = false) {
        var scriptedBrainFactoriesResolved = scriptedBrainFactories ?? new Dictionary<int, Func<BotBrain>>();
        var configResolved = config ?? new SimConfig();
        var rewardWeightsResolved = rewardWeights ?? new RewardWeights();
        _template = template;
        MapId = mapId;
        SlotSpecs = slotSpecs;
        ControlledSlots = controlledSlots;
        _scriptedBrainFactories = scriptedBrainFactoriesResolved;
        Config = configResolved;
        RewardWeights = rewardWeightsResolved;
        TickStepMs = tickStepMs;
        MaxTicks = maxTicks;
        _channelGrade = channelGrade;
        _isPracticeMode = isPracticeMode;
        Width = template?.Width ?? SimConfig.DefaultBoardCols;
        Height = template?.Height ?? SimConfig.DefaultBoardRows;
        Sim = new BattleSimulation(width: Width, height: Height, mapId: mapId, config: configResolved);
        Metrics = new SimMetricsSink();
        _resolvedSpecs = BattleSimulation.ResolveSlotSpawns(template, slotSpecs);
        _controlledMask = new bool[DomainConstants.MaxSessionSlots];
        _prevKills = new int[DomainConstants.MaxSessionSlots];
        _prevDeaths = new int[DomainConstants.MaxSessionSlots];
        _prevTrapsInflicted = new int[DomainConstants.MaxSessionSlots];
        _prevTrapsSuffered = new int[DomainConstants.MaxSessionSlots];
        _prevRescues = new int[DomainConstants.MaxSessionSlots];
        _prevBoxes = new int[DomainConstants.MaxSessionSlots];
        _prevItems = new int[DomainConstants.MaxSessionSlots];
        RewardsBuf = new float[controlledSlots.Length];
        CurrentSeed = 0;
        EpisodeTicks = 0;
        Done = false;
        Truncated = false;
        foreach (var s in controlledSlots) {
            if (((uint)(s) < (uint)_controlledMask.Length)) _controlledMask[s] = true;
        }
        var nonControlled = _resolvedSpecs.Where(it => ((uint)(it.SlotId) < (uint)_controlledMask.Length)&& !_controlledMask[it.SlotId]).ToList();
        _scriptedSlots = Enumerable.Range(0, nonControlled.Count).Select(it => nonControlled[it].SlotId).ToArray();
        _scriptedBrains = Enumerable.Range(0, nonControlled.Count).Select(i => {
        var sid = nonControlled[i].SlotId;
        var factory = scriptedBrainFactoriesResolved[sid];
        return factory?.Invoke() ?? new DummyBotBrain();
            }).ToArray();
    }

    // Kotlin 可选参数位于必填参数之前：省略该参数的调用走此重载，默认值与原版一致。
    public BattleGymEnv(MapTemplate? template, IReadOnlyList<SimSlotSpec> slotSpecs, int[] controlledSlots, IReadOnlyDictionary<int, Func<BotBrain>>? scriptedBrainFactories = null, SimConfig? config = null, RewardWeights? rewardWeights = null, long tickStepMs = SimConfig.DefaultTickMs, int maxTicks = 6_000, int channelGrade = 0, bool isPracticeMode = false) : this(template, 0, slotSpecs, controlledSlots, scriptedBrainFactories, config, rewardWeights, tickStepMs, maxTicks, channelGrade, isPracticeMode) { }

    public int Width { get; }

    public int Height { get; }

    public int NumAgents => ControlledSlots.Length;

    public BattleSimulation Sim { get; }

    public SimMetricsSink Metrics { get; }

    private readonly IReadOnlyList<SimSlotSpec> _resolvedSpecs;

    private int[] _scriptedSlots;

    private BotBrain[] _scriptedBrains;

    private readonly bool[] _controlledMask;

    private readonly int[] _prevKills;

    private readonly int[] _prevDeaths;

    private readonly int[] _prevTrapsInflicted;

    private readonly int[] _prevTrapsSuffered;

    private readonly int[] _prevRescues;

    private readonly int[] _prevBoxes;

    private readonly int[] _prevItems;

    public float[] RewardsBuf { get; }

    public int CurrentSeed { get; private set; }

    public int EpisodeTicks { get; private set; }

    public bool Done { get; private set; }

    public bool Truncated { get; private set; }

    public GymStepResult Reset(int? seed = null) {
        var seedResolved = seed ?? CurrentSeed + 1;
        CurrentSeed = seedResolved;
        EpisodeTicks = 0;
        Done = false;
        Truncated = false;
        Array.Fill(RewardsBuf, 0f);
        Sim.ResetFromMapTemplate(
                    template: _template,
                    slotSpecs: _resolvedSpecs,
                    randomSeed: seedResolved,
                    mapId: MapId,
                    config: Config,
                    channelGrade: _channelGrade,
                    isPracticeMode: _isPracticeMode,
                    startNowMs: 0L
                );
        Metrics.Reset();
        foreach (var b in _scriptedBrains) b.Reset();
        SnapshotPrevMetrics();
        return new GymStepResult(done: false, truncated: false, outcome: null, ticks: 0, elapsedMs: 0L, rewards: RewardsBuf);
    }

    //
    // 推进环境 `frameSkip` 帧（默认 1 帧 = 33ms；RL 常用 3~4 帧 ≈ 100~132ms 决策间隔）。
    //
    // @param actions 长度等于 [numAgents]，每项取值 `0 until 10`（见 [BattleActionSpace]）。
    //
    public GymStepResult Step(int[] actions, int frameSkip = 1) {
        if (!(actions.Length >= ControlledSlots.Length)) throw new ArgumentException($"Expected at least {ControlledSlots.Length} actions, got {actions.Length}");
        Array.Fill(RewardsBuf, 0f);
        if (Done) {
            return new GymStepResult(done: true, truncated: Truncated, outcome: Sim.Outcome, ticks: EpisodeTicks, elapsedMs: Sim.ElapsedMs, rewards: RewardsBuf);
        }
        var steps = Math.Max(frameSkip, 1);
        var dtMs = Math.Clamp(TickStepMs, 1L, 200L);
        for (int s = 0, sLimit = steps; s < sLimit; s++) {
            // 1) 注入外部 RL Agent 动作
            for (int i = 0, iLimit = ControlledSlots.Length; i < iLimit; i++) {
                var slotId = ControlledSlots[i];
                var action = actions[i];
                Sim.SetIntent(
                                    slotId: slotId,
                                    move: BattleActionSpace.DecodeMove(action),
                                    placeBomb: BattleActionSpace.DecodePlaceBomb(action)
                                );
            }
            // 2) 非外部控制槽位由内置脚本大脑决策
            for (int i = 0, iLimit = _scriptedSlots.Length; i < iLimit; i++) {
                var slotId = _scriptedSlots[i];
                var slot = Sim.Slots[slotId];
                if (!slot.IsAlive || slot.IsRideAnimLocked(Sim.NowMs) || slot.IsSpringJumping(Sim.NowMs)) continue;
                if (slot.IsTrapped && slot.Stats.ActiveItemKind != ActiveItemKind.Needle) continue;
                var intent = _scriptedBrains[i].DecideBattle(Sim.ObservationView(slotId));
                Sim.SetIntent(slotId, intent);
            }
            Metrics.CurrentElapsedMs = Sim.ElapsedMs + dtMs;
            Sim.Step(dtMs, Metrics);
            EpisodeTicks++;
            if (Sim.IsFinished || EpisodeTicks >= MaxTicks) break;
        }
        if (Sim.IsFinished) {
            Done = true;
            Truncated = false;
        } else if (EpisodeTicks >= MaxTicks) {
            Done = true;
            Truncated = true;
        }
        var finalOutcome = (Done ? (Sim.Outcome ?? Sim.PendingOutcome ?? SimMatchOutcome.Draw) : null);
        ComputeStepRewards(finalOutcome);
        SnapshotPrevMetrics();
        return new GymStepResult(done: Done, truncated: Truncated, outcome: finalOutcome, ticks: EpisodeTicks, elapsedMs: Sim.ElapsedMs, rewards: RewardsBuf);
    }

    public BattleObservationView ObservationViewForAgent(int agentIndex) => Sim.ObservationView(ControlledSlots[agentIndex]);

    public void WriteAgentFeatures(int agentIndex, float[] spatialOut, int spatialOffset, float[] scalarOut, int scalarOffset = 0) {
        var view = ObservationViewForAgent(agentIndex);
        BattleFeatureEncoder.EncodeSpatial(
                    view: view,
                    output: spatialOut,
                    offset: spatialOffset,
                    bombFuseMs: (float)(Config.BombFuseMs)
                );
        BattleFeatureEncoder.EncodeScalars(
                    view: view,
                    output: scalarOut,
                    offset: scalarOffset,
                    matchTimeoutMs: (float)(Math.Max(Config.MatchTimeoutMs, 1L))
                );
    }

    // Kotlin 可选参数位于必填参数之前：省略该参数的调用走此重载，默认值与原版一致。
    public void WriteAgentFeatures(int agentIndex, float[] spatialOut, float[] scalarOut, int scalarOffset = 0) {
        WriteAgentFeatures(agentIndex, spatialOut, 0, scalarOut, scalarOffset);
    }

    private void ComputeStepRewards(SimMatchOutcome? finalOutcome) {
        var w = RewardWeights;
        for (int i = 0, iLimit = ControlledSlots.Length; i < iLimit; i++) {
            var s = ControlledSlots[i];
            var r = w.StepPenalty;
            r += (Metrics.Kills[s] - _prevKills[s]) * w.KillReward;
            r += (Metrics.Deaths[s] - _prevDeaths[s]) * w.DeathPenalty;
            r += (Metrics.TrapsInflicted[s] - _prevTrapsInflicted[s]) * w.TrapInflictedReward;
            r += (Metrics.TrapsSuffered[s] - _prevTrapsSuffered[s]) * w.TrapSufferedPenalty;
            r += (Metrics.Rescues[s] - _prevRescues[s]) * w.RescueReward;
            r += (Metrics.BoxesDestroyed[s] - _prevBoxes[s]) * w.BoxDestroyedReward;
            r += (Metrics.ItemsPicked[s] - _prevItems[s]) * w.ItemPickedReward;
            if (finalOutcome != null) {
                var team = Sim.Slots[s].TeamId;
                r += ((Func<float>)(() => {
                var whenSubject = finalOutcome;
                if (whenSubject == SimMatchOutcome.Draw) {
                return w.DrawReward;
                }
                if (whenSubject is SimMatchOutcome.TeamWin) {
                return (((SimMatchOutcome.TeamWin)finalOutcome).TeamId == team ? w.WinReward : w.LoseReward);
                }
                throw new InvalidOperationException();
                }))();
            }
            RewardsBuf[i] = r;
        }
    }

    private void SnapshotPrevMetrics() {
        Array.Copy(Metrics.Kills, _prevKills, Metrics.Kills.Length);
        Array.Copy(Metrics.Deaths, _prevDeaths, Metrics.Deaths.Length);
        Array.Copy(Metrics.TrapsInflicted, _prevTrapsInflicted, Metrics.TrapsInflicted.Length);
        Array.Copy(Metrics.TrapsSuffered, _prevTrapsSuffered, Metrics.TrapsSuffered.Length);
        Array.Copy(Metrics.Rescues, _prevRescues, Metrics.Rescues.Length);
        Array.Copy(Metrics.BoxesDestroyed, _prevBoxes, Metrics.BoxesDestroyed.Length);
        Array.Copy(Metrics.ItemsPicked, _prevItems, Metrics.ItemsPicked.Length);
    }

    public static BattleGymEnv ForMapName(string mapName, IReadOnlyList<SimSlotSpec> slotSpecs, int[] controlledSlots, IReadOnlyDictionary<int, Func<BotBrain>>? scriptedBrainFactories = null, SimConfig? config = null, RewardWeights? rewardWeights = null, long tickStepMs = SimConfig.DefaultTickMs, int maxTicks = 6_000) {
        var scriptedBrainFactoriesResolved = scriptedBrainFactories ?? new Dictionary<int, Func<BotBrain>>();
        var configResolved = config ?? new SimConfig();
        var rewardWeightsResolved = rewardWeights ?? new RewardWeights();
        var refValue = MapCatalog.RefByName(mapName);
        var tpl = (MapCatalog.ByName.GetValueOrDefault(mapName) ?? throw new ArgumentException($"Unknown map template '{mapName}'"));
        return new BattleGymEnv(template: tpl, mapId: refValue?.MapId ?? 0, slotSpecs: slotSpecs, controlledSlots: controlledSlots, scriptedBrainFactories: scriptedBrainFactoriesResolved, config: configResolved, rewardWeights: rewardWeightsResolved, tickStepMs: tickStepMs, maxTicks: maxTicks);
    }
}

//
// 向量化多环境并行采样器（供 PPO / A2C / IMPALA 等批量推理强化学习使用）：
// - 同时持有 `numEnvs` 个完全独立的 [BattleGymEnv]；
// - 支持自动重置已完成回合（`autoReset = true`）与批量连续张量输出，便于一次性送入 GPU/矩阵推理。
//
public sealed class VectorizedBattleEnv : IDisposable {
    public IReadOnlyList<BattleGymEnv> Envs { get; }

    private readonly int _parallelism;

    public VectorizedBattleEnv(IReadOnlyList<BattleGymEnv> envs, int parallelism = 1) {
        Envs = envs;
        _parallelism = parallelism;
        // 原版固定线程池改为 Parallel.For 分块（见 StepBatch），此处仅记录是否启用并行。
        _pool = parallelism > 1 && envs.Count > 1;
        DonesBuf = new bool[envs.Count];
        TruncatedsBuf = new bool[envs.Count];
        RewardsFlatBuf = new float[envs.Count * NumAgentsPerEnv];
    }

    public int NumEnvs => Envs.Count;

    public int NumAgentsPerEnv => Envs.First().NumAgents;

    public int Rows => Envs.First().Height;

    public int Cols => Envs.First().Width;

    private readonly bool _pool;

    public bool[] DonesBuf { get; }

    public bool[] TruncatedsBuf { get; }

    public float[] RewardsFlatBuf { get; }

    public void ResetAll(int baseSeed = 0) {
        for (int e = 0, eLimit = Envs.Count; e < eLimit; e++) {
            Envs[e].Reset(baseSeed + e);
            DonesBuf[e] = false;
            TruncatedsBuf[e] = false;
        }
        Array.Fill(RewardsFlatBuf, 0f);
    }

    //
    // 批量推进一步：
    // @param actionsBatch 长度为 `numEnvs` 的动作数组列表（每项长度 `numAgentsPerEnv`）；
    // @param autoReset 回合结束时是否自动以新种子 `reset()`，同时保留本步终局 `donesBuf` 与 `rewardsFlatBuf`。
    //
    public void StepBatch(int[][] actionsBatch, int frameSkip = 1, bool autoReset = true) {
        if (!(actionsBatch.Length == Envs.Count)) throw new ArgumentException($"Expected {Envs.Count} action arrays, got {actionsBatch.Length}");
        var agents = NumAgentsPerEnv;
        void RunEnv(int e) {
            var env = Envs[e];
            var res = env.Step(actionsBatch[e], frameSkip);
            DonesBuf[e] = res.Done;
            TruncatedsBuf[e] = res.Truncated;
            var baseValue = e * agents;
            for (int a = 0, aLimit = agents; a < aLimit; a++) {
                RewardsFlatBuf[baseValue + a] = res.Rewards[a];
            }
            if (autoReset && res.Done) {
                env.Reset(env.CurrentSeed + Envs.Count);
            }
        }
        if (!_pool) {
            for (int e = 0, eLimit = Envs.Count; e < eLimit; e++) RunEnv(e);
        } else {
            var chunkSize = Math.Max(1, (Envs.Count + _parallelism - 1) / _parallelism);
            var chunkCount = (Envs.Count + chunkSize - 1) / chunkSize;
            // 原版 Executors 固定线程池 + invokeAll 分块；等价改为 Parallel.For 分块，
            // 每块独享 env 实例，结果写入下标对应缓冲区，顺序与原版一致；
            // 异常由原版 ExecutionException 变为 AggregateException。
            Parallel.For(0, chunkCount, new ParallelOptions { MaxDegreeOfParallelism = _parallelism }, chunk => {
                var fromValue = chunk * chunkSize;
                var to = Math.Min(fromValue + chunkSize, Envs.Count);
                for (int e = fromValue; e < to; e++) RunEnv(e);
            });
        }
    }

    // 将所有环境、指定 agent 槽位的观测连续写入批量张量缓冲区 `[numEnvs, C, H, W]` 与 `[numEnvs, S]`。
    public void WriteBatchFeatures(int agentIndex, float[] spatialBatchOut, float[] scalarBatchOut) {
        var spatialStride = BattleFeatureEncoder.SpatialSize(Rows, Cols);
        var scalarStride = BattleFeatureEncoder.ScalarDim;
        for (int e = 0, eLimit = Envs.Count; e < eLimit; e++) {
            Envs[e].WriteAgentFeatures(
                            agentIndex: agentIndex,
                            spatialOut: spatialBatchOut,
                            spatialOffset: e * spatialStride,
                            scalarOut: scalarBatchOut,
                            scalarOffset: e * scalarStride
                        );
        }
    }

    public void Dispose() {
        // 原版关闭线程池；Parallel.For 无常驻线程，无需释放。
    }
}
