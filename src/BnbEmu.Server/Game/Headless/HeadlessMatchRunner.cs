// 移植自 BnbEmu main/kotlin/bnbemu/utils/headless/HeadlessMatchRunner.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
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

// 无头仿真中单个参战槽位的配置。
public sealed class HeadlessSlotConfig {
    public int SlotId { get; }

    public int TeamId { get; }

    public Func<BotBrain> BrainFactory { get; }

    public int BomberId { get; }

    public int SpawnPosX { get; }

    public int SpawnPosY { get; }

    public HeadlessSlotConfig(int slotId, int teamId, Func<BotBrain>? brainFactory = null, int bomberId = 0, int spawnPosX = -1, int spawnPosY = -1) {
        var brainFactoryResolved = brainFactory ?? (() => BotBrainRegistry.Create());
        SlotId = slotId;
        TeamId = teamId;
        BrainFactory = brainFactoryResolved;
        BomberId = bomberId;
        SpawnPosX = spawnPosX;
        SpawnPosY = spawnPosY;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public HeadlessSlotConfig Copy(int? slotId = null, int? teamId = null, Func<BotBrain>? brainFactory = null, int? bomberId = null, int? spawnPosX = null, int? spawnPosY = null) => new HeadlessSlotConfig(slotId: slotId ?? SlotId, teamId: teamId ?? TeamId, brainFactory: brainFactory ?? BrainFactory, bomberId: bomberId ?? BomberId, spawnPosX: spawnPosX ?? SpawnPosX, spawnPosY: spawnPosY ?? SpawnPosY);

    public override bool Equals(object? obj) => obj is HeadlessSlotConfig other && EqualityComparer<int>.Default.Equals(SlotId, other.SlotId) && EqualityComparer<int>.Default.Equals(TeamId, other.TeamId) && EqualityComparer<Func<BotBrain>>.Default.Equals(BrainFactory, other.BrainFactory) && EqualityComparer<int>.Default.Equals(BomberId, other.BomberId) && EqualityComparer<int>.Default.Equals(SpawnPosX, other.SpawnPosX) && EqualityComparer<int>.Default.Equals(SpawnPosY, other.SpawnPosY);

    public override int GetHashCode() => HashCode.Combine(SlotId, TeamId, BrainFactory, BomberId, SpawnPosX, SpawnPosY);

    public override string ToString() => $"HeadlessSlotConfig(slotId={SlotId}, teamId={TeamId}, brainFactory={BrainFactory}, bomberId={BomberId}, spawnPosX={SpawnPosX}, spawnPosY={SpawnPosY})";
}

public sealed class HeadlessMatchSpec {
    public MapTemplate? Template { get; }

    public int MapId { get; }

    public IReadOnlyList<HeadlessSlotConfig> Slots { get; }

    public int Seed { get; }

    public SimConfig Config { get; }

    public long TickStepMs { get; }

    // 每隔多少仿真帧调用一次 Brain 决策（1 = 每 33ms 决策；3 ≈ 每 100ms 决策，可进一步提速）。

    public int DecisionIntervalTicks { get; }

    public int MaxTicks { get; }

    public int ChannelGrade { get; }

    public bool IsPracticeMode { get; }

    public HeadlessMatchSpec(MapTemplate? template, int mapId, IReadOnlyList<HeadlessSlotConfig> slots, int seed = 0, SimConfig? config = null, long tickStepMs = SimConfig.DefaultTickMs, int decisionIntervalTicks = 1, int maxTicks = 6_000, int channelGrade = 0, bool isPracticeMode = false) {
        var configResolved = config ?? new SimConfig();
        Template = template;
        MapId = mapId;
        Slots = slots;
        Seed = seed;
        Config = configResolved;
        TickStepMs = tickStepMs;
        DecisionIntervalTicks = decisionIntervalTicks;
        MaxTicks = maxTicks;
        ChannelGrade = channelGrade;
        IsPracticeMode = isPracticeMode;
    }

    // Kotlin 可选参数位于必填参数之前：省略该参数的调用走此重载，默认值与原版一致。
    public HeadlessMatchSpec(MapTemplate? template, IReadOnlyList<HeadlessSlotConfig> slots, int seed = 0, SimConfig? config = null, long tickStepMs = SimConfig.DefaultTickMs, int decisionIntervalTicks = 1, int maxTicks = 6_000, int channelGrade = 0, bool isPracticeMode = false) : this(template, 0, slots, seed, config, tickStepMs, decisionIntervalTicks, maxTicks, channelGrade, isPracticeMode) { }

    public static HeadlessMatchSpec ForMapName(string mapName, IReadOnlyList<HeadlessSlotConfig> slots, int seed = 0, SimConfig? config = null, long tickStepMs = SimConfig.DefaultTickMs, int decisionIntervalTicks = 1, int maxTicks = 6_000) {
        var configResolved = config ?? new SimConfig();
        var refValue = MapCatalog.RefByName(mapName);
        var tpl = (MapCatalog.ByName.GetValueOrDefault(mapName) ?? throw new ArgumentException($"Unknown map template '{mapName}'"));
        return new HeadlessMatchSpec(template: tpl, mapId: refValue?.MapId ?? 0, slots: slots, seed: seed, config: configResolved, tickStepMs: tickStepMs, decisionIntervalTicks: decisionIntervalTicks, maxTicks: maxTicks);
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public HeadlessMatchSpec Copy(MapTemplate? template = null, int? mapId = null, IReadOnlyList<HeadlessSlotConfig>? slots = null, int? seed = null, SimConfig? config = null, long? tickStepMs = null, int? decisionIntervalTicks = null, int? maxTicks = null, int? channelGrade = null, bool? isPracticeMode = null) => new HeadlessMatchSpec(template: template ?? Template, mapId: mapId ?? MapId, slots: slots ?? Slots, seed: seed ?? Seed, config: config ?? Config, tickStepMs: tickStepMs ?? TickStepMs, decisionIntervalTicks: decisionIntervalTicks ?? DecisionIntervalTicks, maxTicks: maxTicks ?? MaxTicks, channelGrade: channelGrade ?? ChannelGrade, isPracticeMode: isPracticeMode ?? IsPracticeMode);

    public override bool Equals(object? obj) => obj is HeadlessMatchSpec other && EqualityComparer<MapTemplate?>.Default.Equals(Template, other.Template) && EqualityComparer<int>.Default.Equals(MapId, other.MapId) && (Slots is null ? other.Slots is null : other.Slots is not null && Slots.SequenceEqual(other.Slots)) && EqualityComparer<int>.Default.Equals(Seed, other.Seed) && EqualityComparer<SimConfig>.Default.Equals(Config, other.Config) && EqualityComparer<long>.Default.Equals(TickStepMs, other.TickStepMs) && EqualityComparer<int>.Default.Equals(DecisionIntervalTicks, other.DecisionIntervalTicks) && EqualityComparer<int>.Default.Equals(MaxTicks, other.MaxTicks) && EqualityComparer<int>.Default.Equals(ChannelGrade, other.ChannelGrade) && EqualityComparer<bool>.Default.Equals(IsPracticeMode, other.IsPracticeMode);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(Template);
            hash.Add(MapId);
            hash.Add(Slots);
            hash.Add(Seed);
            hash.Add(Config);
            hash.Add(TickStepMs);
            hash.Add(DecisionIntervalTicks);
            hash.Add(MaxTicks);
            hash.Add(ChannelGrade);
            hash.Add(IsPracticeMode);
            return hash.ToHashCode();
        }

    public override string ToString() => $"HeadlessMatchSpec(template={Template}, mapId={MapId}, slots={Slots}, seed={Seed}, config={Config}, tickStepMs={TickStepMs}, decisionIntervalTicks={DecisionIntervalTicks}, maxTicks={MaxTicks}, channelGrade={ChannelGrade}, isPracticeMode={IsPracticeMode})";
}

// 单局无头仿真结果（含终局胜负与逐槽进化适应度统计）。
public sealed class HeadlessMatchResult {
    public int Seed { get; }

    public int MapId { get; }

    public SimMatchOutcome Outcome { get; }

    public int Ticks { get; }

    public long ElapsedMs { get; }

    public IReadOnlyDictionary<int, SlotMatchMetrics> SlotMetrics { get; }

    public HeadlessMatchResult(int seed, int mapId, SimMatchOutcome outcome, int ticks, long elapsedMs, IReadOnlyDictionary<int, SlotMatchMetrics> slotMetrics) {
        Seed = seed;
        MapId = mapId;
        Outcome = outcome;
        Ticks = ticks;
        ElapsedMs = elapsedMs;
        SlotMetrics = slotMetrics;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public HeadlessMatchResult Copy(int? seed = null, int? mapId = null, SimMatchOutcome? outcome = null, int? ticks = null, long? elapsedMs = null, IReadOnlyDictionary<int, SlotMatchMetrics>? slotMetrics = null) => new HeadlessMatchResult(seed: seed ?? Seed, mapId: mapId ?? MapId, outcome: outcome ?? Outcome, ticks: ticks ?? Ticks, elapsedMs: elapsedMs ?? ElapsedMs, slotMetrics: slotMetrics ?? SlotMetrics);

    public override bool Equals(object? obj) => obj is HeadlessMatchResult other && EqualityComparer<int>.Default.Equals(Seed, other.Seed) && EqualityComparer<int>.Default.Equals(MapId, other.MapId) && EqualityComparer<SimMatchOutcome>.Default.Equals(Outcome, other.Outcome) && EqualityComparer<int>.Default.Equals(Ticks, other.Ticks) && EqualityComparer<long>.Default.Equals(ElapsedMs, other.ElapsedMs) && (SlotMetrics is null ? other.SlotMetrics is null : other.SlotMetrics is not null && SlotMetrics.Count == other.SlotMetrics.Count && SlotMetrics.All(kv => other.SlotMetrics.TryGetValue(kv.Key, out var v) && EqualityComparer<object>.Default.Equals(kv.Value, v)));

    public override int GetHashCode() => HashCode.Combine(Seed, MapId, Outcome, Ticks, ElapsedMs, SlotMetrics);

    public override string ToString() => $"HeadlessMatchResult(seed={Seed}, mapId={MapId}, outcome={Outcome}, ticks={Ticks}, elapsedMs={ElapsedMs}, slotMetrics={SlotMetrics})";
}

public sealed class BatchEvalSummary {
    public int TotalMatches { get; }

    public IReadOnlyDictionary<int, int> TeamWins { get; }

    public int Draws { get; }

    public long TotalTicks { get; }

    public long WallTimeMs { get; }

    public IReadOnlyList<HeadlessMatchResult> Results { get; }

    public BatchEvalSummary(int totalMatches, IReadOnlyDictionary<int, int> teamWins, int draws, long totalTicks, long wallTimeMs, IReadOnlyList<HeadlessMatchResult> results) {
        TotalMatches = totalMatches;
        TeamWins = teamWins;
        Draws = draws;
        TotalTicks = totalTicks;
        WallTimeMs = wallTimeMs;
        Results = results;
    }

    public double MatchesPerSec => (WallTimeMs <= 0L ? (double)(TotalMatches) : TotalMatches * 1000.0 / WallTimeMs);

    public double TicksPerSec => (WallTimeMs <= 0L ? (double)(TotalTicks) : TotalTicks * 1000.0 / WallTimeMs);

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public BatchEvalSummary Copy(int? totalMatches = null, IReadOnlyDictionary<int, int>? teamWins = null, int? draws = null, long? totalTicks = null, long? wallTimeMs = null, IReadOnlyList<HeadlessMatchResult>? results = null) => new BatchEvalSummary(totalMatches: totalMatches ?? TotalMatches, teamWins: teamWins ?? TeamWins, draws: draws ?? Draws, totalTicks: totalTicks ?? TotalTicks, wallTimeMs: wallTimeMs ?? WallTimeMs, results: results ?? Results);

    public override bool Equals(object? obj) => obj is BatchEvalSummary other && EqualityComparer<int>.Default.Equals(TotalMatches, other.TotalMatches) && (TeamWins is null ? other.TeamWins is null : other.TeamWins is not null && TeamWins.Count == other.TeamWins.Count && TeamWins.All(kv => other.TeamWins.TryGetValue(kv.Key, out var v) && EqualityComparer<object>.Default.Equals(kv.Value, v))) && EqualityComparer<int>.Default.Equals(Draws, other.Draws) && EqualityComparer<long>.Default.Equals(TotalTicks, other.TotalTicks) && EqualityComparer<long>.Default.Equals(WallTimeMs, other.WallTimeMs) && (Results is null ? other.Results is null : other.Results is not null && Results.SequenceEqual(other.Results));

    public override int GetHashCode() => HashCode.Combine(TotalMatches, TeamWins, Draws, TotalTicks, WallTimeMs, Results);

    public override string ToString() => $"BatchEvalSummary(totalMatches={TotalMatches}, teamWins={TeamWins}, draws={Draws}, totalTicks={TotalTicks}, wallTimeMs={WallTimeMs}, results={Results})";
}

//
// 高速无头对局运行器（专为 Bot 进化评测、参数调优与锦标赛设计）：
// - 纯同步紧循环，零 Netty / 零锁 / 零日志 I/O；
// - 复用每线程独立的 [BattleSimulation] 与 [SimMetricsSink]，极大降低 GC；
// - 支持多核并行批量跑数千局，结果严格按输入顺序确定性返回。
//
public static class HeadlessMatchRunner {
    public static HeadlessMatchResult RunMatch(HeadlessMatchSpec spec, bool collectMetrics = true, BattleSimulation? reusableSim = null, SimMetricsSink? reusableMetrics = null) {
        var tpl = spec.Template;
        var width = tpl?.Width ?? SimConfig.DefaultBoardCols;
        var height = tpl?.Height ?? SimConfig.DefaultBoardRows;
        var sim = (reusableSim != null && reusableSim.Width == width && reusableSim.Height == height ? reusableSim : new BattleSimulation(width: width, height: height, mapId: spec.MapId, config: spec.Config));
        var slotSpecs = new List<SimSlotSpec>(spec.Slots.Count);
        var brainSlots = new int[spec.Slots.Count];
        var brains = new BotBrain?[spec.Slots.Count];
        for (int i = 0, iLimit = spec.Slots.Count; i < iLimit; i++) {
            var sc = spec.Slots[i];
            slotSpecs.Add(new SimSlotSpec(slotId: sc.SlotId, teamId: sc.TeamId, bomberId: sc.BomberId, isSimulated: true, spawnPosX: sc.SpawnPosX, spawnPosY: sc.SpawnPosY));
            brainSlots[i] = sc.SlotId;
            brains[i] = sc.BrainFactory().Also(it => it.Reset());
        }
        sim.ResetFromMapTemplate(
                    template: tpl,
                    slotSpecs: slotSpecs,
                    randomSeed: spec.Seed,
                    mapId: spec.MapId,
                    config: spec.Config,
                    channelGrade: spec.ChannelGrade,
                    isPracticeMode: spec.IsPracticeMode,
                    startNowMs: 0L
                );
        var metrics = (collectMetrics ? (reusableMetrics ?? new SimMetricsSink()).Also(it => it.Reset()) : null);
        var decisionInterval = Math.Max(spec.DecisionIntervalTicks, 1);
        var dtMs = Math.Clamp(spec.TickStepMs, 1L, 200L);
        var maxTicks = Math.Max(spec.MaxTicks, 1);
        var ticks = 0;
        while (!sim.IsFinished && ticks < maxTicks) {
            if (ticks % decisionInterval == 0) {
                for (int i = 0, iLimit = brainSlots.Length; i < iLimit; i++) {
                    var slotId = brainSlots[i];
                    var slot = sim.Slots[slotId];
                    if (!slot.IsAlive || slot.IsRideAnimLocked(sim.NowMs) || slot.IsSpringJumping(sim.NowMs)) continue;
                    if (slot.IsTrapped && slot.Stats.ActiveItemKind != ActiveItemKind.Needle) continue;
                    var view = sim.ObservationView(slotId);
                    var intent = brains[i]!.DecideBattle(view);
                    sim.SetIntent(slotId, intent);
                }
            }
            metrics?.CurrentElapsedMs = sim.ElapsedMs + dtMs;
            sim.Step(dtMs, metrics);
            ticks++;
        }
        var finalOutcome = sim.Outcome ?? sim.PendingOutcome ?? SimMatchOutcome.Draw;
        Dictionary<int, SlotMatchMetrics> metricsMap;
        if (metrics != null) {
            var map = new Dictionary<int, SlotMatchMetrics>(spec.Slots.Count);
            foreach (var sc in spec.Slots) {
                map[sc.SlotId] = metrics.SnapshotSlot(sim.Slots[sc.SlotId], sim.ElapsedMs);
            }
            metricsMap = map;
        } else {
            metricsMap = new Dictionary<int, SlotMatchMetrics>();
        }
        return new HeadlessMatchResult(seed: spec.Seed, mapId: spec.MapId, outcome: finalOutcome, ticks: ticks, elapsedMs: sim.ElapsedMs, slotMetrics: metricsMap);
    }

    //
    // 多核并行运行批量无头对局（每线程独享复用 [BattleSimulation] 与 [SimMetricsSink]，零锁竞争）。
    //
    public static BatchEvalSummary RunBatch(IReadOnlyList<HeadlessMatchSpec> specs, int? parallelism = null, bool collectMetrics = true) {
        var parallelismResolved = parallelism ?? Environment.ProcessorCount;
        if (specs.Count == 0) {
            return new BatchEvalSummary(totalMatches: 0, teamWins: new Dictionary<int, int>(), draws: 0, totalTicks: 0L, wallTimeMs: 0L, results: []);
        }
        var startTimestamp = Stopwatch.GetTimestamp();
        var threads = Math.Clamp(parallelismResolved, 1, specs.Count);
        var resultsArray = new HeadlessMatchResult?[specs.Count];
        if (threads == 1) {
            BattleSimulation? localSim = null;
            var localMetrics = (collectMetrics ? new SimMetricsSink() : null);
            for (int i = 0, iLimit = specs.Count; i < iLimit; i++) {
                var spec = specs[i];
                var w = spec.Template?.Width ?? SimConfig.DefaultBoardCols;
                var h = spec.Template?.Height ?? SimConfig.DefaultBoardRows;
                if (localSim == null || localSim.Width != w || localSim.Height != h) {
                    localSim = new BattleSimulation(width: w, height: h, mapId: spec.MapId, config: spec.Config);
                }
                resultsArray[i] = RunMatch(spec, collectMetrics, localSim, localMetrics);
            }
        } else {
            var chunkSize = Math.Max(1, (specs.Count + threads - 1) / threads);
            var chunkCount = (specs.Count + chunkSize - 1) / chunkSize;
            // 原版 Executors 固定线程池 + invokeAll 分块；等价改为 Parallel.For 分块，
            // 每块独享 BattleSimulation 与 SimMetricsSink，结果按输入顺序回填；
            // 异常由原版 ExecutionException 变为 AggregateException。
            Parallel.For(0, chunkCount, new ParallelOptions { MaxDegreeOfParallelism = threads }, chunk => {
                var fromValue = chunk * chunkSize;
                var to = Math.Min(fromValue + chunkSize, specs.Count);
                BattleSimulation? localSim = null;
                var localMetrics = collectMetrics ? new SimMetricsSink() : null;
                for (int i = fromValue; i < to; i++) {
                    var spec = specs[i];
                    var w = spec.Template?.Width ?? SimConfig.DefaultBoardCols;
                    var h = spec.Template?.Height ?? SimConfig.DefaultBoardRows;
                    if (localSim == null || localSim.Width != w || localSim.Height != h) {
                        localSim = new BattleSimulation(width: w, height: h, mapId: spec.MapId, config: spec.Config);
                    }
                    resultsArray[i] = RunMatch(spec, collectMetrics, localSim, localMetrics);
                }
            });
        }
        var wallTimeMs = (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        var results = resultsArray.Select(it => it!).ToList();
        var teamWins = new Dictionary<int, int>();
        var draws = 0;
        var totalTicks = 0L;
        foreach (var r in results) {
            totalTicks += r.Ticks;
            var o = r.Outcome;
            if (o is SimMatchOutcome.TeamWin) {
                teamWins[((SimMatchOutcome.TeamWin)o).TeamId] = (teamWins.GetValueOrDefault(((SimMatchOutcome.TeamWin)o).TeamId, 0)) + 1;
            }
            else if (o == SimMatchOutcome.Draw) {
                draws++;
            }
        }
        return new BatchEvalSummary(totalMatches: results.Count, teamWins: teamWins, draws: draws, totalTicks: totalTicks, wallTimeMs: wallTimeMs, results: results);
    }
}
