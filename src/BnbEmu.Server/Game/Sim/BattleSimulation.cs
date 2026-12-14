// 移植自 BnbEmu main/kotlin/bnbemu/server/sim/BattleSimulation.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;

namespace BnbEmu.Server.Game.Sim;

//
// 纯确定性、零 Netty / 零锁 / 虚拟时钟驱动的泡泡堂核心战斗仿真引擎。
//
// 设计要点：
// - 单线程无锁、全原语数组索引：单核可稳定跑出数万 tick/s，多局并行直接按局分配到不同线程线性扩展；
// - 统一收口地形、火焰、服务端连锁引爆、像素碰撞与拐角滑动、拾取道具、受困/救援/补刀/超时死亡与阵营胜负判定；
// - 零分配 [observationView] 供高性能 AI / 进化评测 / RL 特征提取直接读取，危险时间图按帧懒计算；
// - 所有副作用通过零装箱 [BattleEventSink] 回调输出（无头模式传 `null` 实现零额外开销，在线模式挂 Netty 适配层）。
//
public sealed class BattleSimulation {
    public int Width { get; }

    public int Height { get; }

    public int MapId { get; set; }

    public SimConfig Config { get; set; }

    public BattleSimulation(int width = SimConfig.DefaultBoardCols, int height = SimConfig.DefaultBoardRows, int mapId = 0, SimConfig? config = null) {
        var configResolved = config ?? new SimConfig();
        Width = width;
        Height = height;
        MapId = mapId;
        Config = configResolved;
        Board = new SimBoard(width: width, height: height, flameWindowMs: configResolved.FlameWindowMs);
        Slots = Enumerable.Range(0, DomainConstants.MaxSessionSlots).Select(it => new SimSlotState(it)).ToArray();
        _bombPool = Enumerable.Range(0, DefaultBombCapacity).Select(it => new SimBomb()).ToArray();
        ActiveBombCount = 0;
        _bombIndexAtCell = Enumerable.Range(0, width * height).Select(it => -1).ToArray();
        _activeBombsBySlot = new int[DomainConstants.MaxSessionSlots];
        _nextBombId = SimConfig.ServerBombIdFirst;
        _chainRows = new int[DefaultBombCapacity];
        _chainCols = new int[DefaultBombCapacity];
        _chainPowers = new int[DefaultBombCapacity];
        _chainOwners = new int[DefaultBombCapacity];
        _chainIds = new int[DefaultBombCapacity];
        _pendingDartBombId = new int[MaxPendingDarts];
        _pendingDartRow = new int[MaxPendingDarts];
        _pendingDartCol = new int[MaxPendingDarts];
        _pendingDartAtMs = new long[MaxPendingDarts];
        PendingDartCount = 0;
        _dropCandidateRows = new int[width * height];
        _dropCandidateCols = new int[width * height];
        _dropRngState = 0;
        NowMs = 0L;
        ElapsedMs = 0L;
        TickCount = 0;
        Phase = SimPhase.Running;
        Outcome = null;
        PendingOutcome = null;
        _resultDispatchAtMs = long.MaxValue;
        _outcomeFromDeathReport = false;
        _stateVersion = 0L;
        _dangerComputedVersion = -1L;
        _cachedTemplate = null;
        _cachedTemplateTiles = null;
        _cachedEmptyTiles = null;
        _reusableView = new SimObservationView(this);
    }

    public SimBoard Board { get; }

    public SimSlotState[] Slots { get; }

    // 紧凑水泡池（默认 128 槽运行期零分配，极端场景按需倍增至 MAX_ACTIVE_BOMBS）
    private SimBomb[] _bombPool;

    public int ActiveBombCount { get; private set; }

    private readonly int[] _bombIndexAtCell;

    private readonly int[] _activeBombsBySlot;

    // 玩家与 Bot 共用的服务端单调递增水泡 ID 计数器（`1000..0x5FFF`）。
    private int _nextBombId;

    // 连锁引爆队列工作区（存 bombPool 内待引爆的水泡的 id / 坐标 / 威力，零分配）
    private int[] _chainRows;

    private int[] _chainCols;

    private int[] _chainPowers;

    private int[] _chainOwners;

    private int[] _chainIds;

    // 飞镖延时引爆固定池（零分配，按 nowMs >= pendingDartAtMs 在 advanceBombs 中引爆目标水泡）
    private readonly int[] _pendingDartBombId;

    private readonly int[] _pendingDartRow;

    private readonly int[] _pendingDartCol;

    private readonly long[] _pendingDartAtMs;

    public int PendingDartCount { get; private set; }

    private readonly int[] _dropCandidateRows;

    private readonly int[] _dropCandidateCols;

    private int _dropRngState;

    public bool HasPendingDartDetonations => PendingDartCount > 0;

    public long NowMs { get; private set; }

    public long ElapsedMs { get; private set; }

    public int TickCount { get; private set; }

    public SimPhase Phase { get; private set; }

    public SimMatchOutcome? Outcome { get; private set; }

    public SimMatchOutcome? PendingOutcome { get; private set; }

    private long _resultDispatchAtMs;

    private bool _outcomeFromDeathReport;

    private long _stateVersion;

    private long _dangerComputedVersion;

    private MapTemplate? _cachedTemplate;

    private InitialCellTile[]? _cachedTemplateTiles;

    private InitialCellTile[]? _cachedEmptyTiles;

    // 复用只读观测视图（单局每帧 0 堆分配）。
    private readonly SimObservationView _reusableView;

    public bool IsFinished => Phase == SimPhase.Finished;

    public SimSlotState? Slot(int slotId) => Slots.GetOrNull(slotId);

    public int ActiveSlotCount() {
        var count = 0;
        foreach (var s in Slots) {
            if (s.HasSeat) count++;
        }
        return count;
    }

    public bool HasActiveBombAt(int row, int col) {
        if (!Board.InBounds(row, col)) return false;
        return _bombIndexAtCell[Board.CellIndex(row, col)] >= 0;
    }

    public int ActiveBombCountForSlot(int slotId) => ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots) ? _activeBombsBySlot[slotId] : 0);

    public SimBomb ActiveBombAt(int index) => _bombPool[index];

    public SimBomb? FindBombById(int bombId) {
        for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
            var b = _bombPool[i];
            if (b.Active && b.Id == bombId) return b;
        }
        return null;
    }

    public IReadOnlyList<SimBomb> CopyActiveBombs() => new List<SimBomb>(ActiveBombCount).Apply(it => {
    for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
        var b = _bombPool[i];
        if (b.Active) it.Add(b.Copy());
    }
        });

    // 重置整局状态（复用全部内部数组，适合 RL `reset()` 与批量评测高频复用）。
    public void Reset(InitialCellTile[] initialTiles, PrecomputedMapItems? precomputedItems, IReadOnlyList<SimSlotSpec> slotSpecs, int? mapId = null, SimConfig? config = null, long startNowMs = 0L) {
        var precomputedItemsResolved = precomputedItems ?? PrecomputedMapItems.Empty;
        var mapIdResolved = mapId ?? this.MapId;
        var configResolved = config ?? this.Config;
        this.MapId = mapIdResolved;
        this.Config = configResolved;
        Board.FlameWindowMs = configResolved.FlameWindowMs;
        Board.Reset(initialTiles, precomputedItemsResolved);
        ClearBombs();
        _nextBombId = SimConfig.ServerBombIdFirst;
        foreach (var s in Slots) s.ResetEmpty();
        foreach (var spec in slotSpecs) {
            var s = Slots.GetOrNull(spec.SlotId);
            if (s is null) continue;
            s.HasSeat = true;
            s.IsSimulated = spec.IsSimulated;
            s.TeamId = spec.TeamId;
            s.BomberId = spec.BomberId;
            s.IsAlive = true;
            s.IsTrapped = false;
            s.TrappedUntilMs = 0L;
            s.DismountInvulnUntilMs = 0L;
            s.RideAnimLockUntilMs = 0L;
            s.ClearShield();
            s.ClearSpringJump();
            s.LastDartAtMs = startNowMs - configResolved.DartCooldownMs;
            s.Stats = ActorBattleStats.FromBase(BattleAttrCatalog.BomberStats(spec.BomberId));
            var (px, py) = (spec.SpawnPosX >= 0 && spec.SpawnPosY >= 0 ? (spec.SpawnPosX, spec.SpawnPosY) : SimConfig.DefaultSpawnPixel(spec.SlotId));
            s.PosX = px;
            s.PosY = py;
            s.GridRow = SimConfig.PixelToGridRow(py, Height);
            s.GridCol = SimConfig.PixelToGridCol(px, Width);
            s.Action = BotMoveDirection.Down.IdleAction;
            s.LastMoveDir = BotMoveDirection.Down;
            s.MoveRemainderSubPx = 0L;
            s.PushTargetCell = -1;
            s.PushDir = BotMoveDirection.None;
            s.PushHoldMs = 0L;
            s.LastBombAtMs = startNowMs - configResolved.MinBombCooldownMs;
            s.IntentMove = BotMoveDirection.None;
            s.IntentPlaceBomb = false;
            s.IntentUseActiveItem = false;
            s.IntentActiveItemDir = BotMoveDirection.None;
        }
        NowMs = startNowMs;
        ElapsedMs = 0L;
        TickCount = 0;
        Phase = SimPhase.Running;
        Outcome = null;
        PendingOutcome = null;
        _resultDispatchAtMs = long.MaxValue;
        _outcomeFromDeathReport = false;
        InvalidateDangerCache();
    }

    // Kotlin 可选参数位于必填参数之前：省略该参数的调用走此重载，默认值与原版一致。
    public void Reset(InitialCellTile[] initialTiles, IReadOnlyList<SimSlotSpec> slotSpecs, int? mapId = null, SimConfig? config = null, long startNowMs = 0L) {
        Reset(initialTiles, null, slotSpecs, mapId, config, startNowMs);
    }

    //
    // 从地图模板与随机种子重置整局仿真状态（统一收口初始地形缓存、确定性道具预计算与缺省出生点补全）：
    // - 同一 [MapTemplate] 实例高频复用时（如 RL `reset()` / 批量无头评测），直接复用缓存的初始地形数组，避免重复拷贝；
    // - 未显式指定坐标（`spawnPosX < 0 || spawnPosY < 0`）的槽位优先按 `template.spawnCell(idx)` 填充，
    // 缺失模板或越界时回退 [SimConfig.defaultSpawnPixel]。
    //
    public void ResetFromMapTemplate(MapTemplate? template, IReadOnlyList<SimSlotSpec> slotSpecs, int randomSeed = 0, int? mapId = null, SimConfig? config = null, int channelGrade = 0, bool isPracticeMode = false, long startNowMs = 0L) {
        var mapIdResolved = mapId ?? this.MapId;
        var configResolved = config ?? this.Config;
        if (template != null) {
            if (!(template.Width == Width && template.Height == Height)) throw new ArgumentException($"MapTemplate size ({template.Width}x{template.Height}) does not match BattleSimulation ({Width}x{Height})");
        }
        var tiles = (template != null ? (object.ReferenceEquals(_cachedTemplate, template) ? _cachedTemplateTiles! : template.CopyInitialTileGrid().Also(it => {
        _cachedTemplate = template;
        _cachedTemplateTiles = it;
            })) : _cachedEmptyTiles ?? Enumerable.Range(0, Width * Height).Select(it => InitialCellTile.Empty).ToArray().Also(it => {
        _cachedEmptyTiles = it;
            }));
        var precomputed = SimScopeHelpers.LetOrNull(template, tpl => MapItemGenerator.Generate(
                        template: tpl,
                        randomSeed: randomSeed,
                        channelGrade: channelGrade,
                        isPracticeMode: isPracticeMode,
                        activePlayerCount: Math.Max(slotSpecs.Count, 1)
                    )) ?? PrecomputedMapItems.Empty;
        _dropRngState = randomSeed;
        Reset(
                    initialTiles: tiles,
                    precomputedItems: precomputed,
                    slotSpecs: ResolveSlotSpawns(template, slotSpecs),
                    mapId: mapIdResolved,
                    config: configResolved,
                    startNowMs: startNowMs
                );
    }

    // 对齐虚拟时钟（在线适配层或单元测试需要自定义起点时间时调用）。
    public void SyncClock(long newNowMs, bool resetElapsed = false) {
        NowMs = newNowMs;
        if (resetElapsed) ElapsedMs = 0L;
        InvalidateDangerCache();
    }

    // 显式设置已过活跃对局时长（在线开局出场动画解锁后从 0 起算时使用）。
    public void SetElapsedMs(long newElapsedMs) {
        ElapsedMs = Math.Max(newElapsedMs, 0L);
    }

    public void ClearBombs() {
        for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
            _bombPool[i].Clear();
        }
        ActiveBombCount = 0;
        PendingDartCount = 0;
        Array.Fill(_bombIndexAtCell, -1);
        Array.Fill(_activeBombsBySlot, 0);
        InvalidateDangerCache();
    }

    public void ClearDynamicState() {
        ClearBombs();
        _nextBombId = SimConfig.ServerBombIdFirst;
        Board.ClearDynamicState();
        foreach (var s in Slots) {
            s.ClearEatenItems();
            s.ClearDeathDrops();
        }
        InvalidateDangerCache();
    }

    //
    // 从 `1000..0x5FFF` 单调递增分配全局水泡 ID（供玩家与 Bot 共用）。
    // 与 `bombToken` 完全解耦，且避开 `600..999` 炮台区间与 `0x6000..0x7FFF` 怪物区间。
    //
    public int AllocateBombId() {
        var span = SimConfig.ServerBombIdLast - SimConfig.ServerBombIdFirst + 1;
        for (var repeatIndex = 0; repeatIndex < span; repeatIndex++) {
            var candidate = _nextBombId;
            _nextBombId = (candidate >= SimConfig.ServerBombIdLast ? SimConfig.ServerBombIdFirst : candidate + 1);
            if (FindBombById(candidate) == null) return candidate;
        }
        return -1;
    }

    public void InvalidateDangerCache() {
        _stateVersion++;
    }

    // ========================================================================
    // 零分配观测视图 & 意图注入
    // ========================================================================
    //
    // 获取指定槽位的零分配只读观测视图（复用内部视图对象）。
    //
    public BattleObservationView ObservationView(int slotId) {
        _reusableView.SelfSlotId = slotId;
        _reusableView.SelfTeamId = Slots.GetOrNull(slotId)?.TeamId ?? 0;
        return _reusableView;
    }

    public int[] EnsureDangerMapComputed() {
        if (_dangerComputedVersion != _stateVersion) {
            Board.ComputeDangerMapInto(_bombPool, ActiveBombCount, NowMs);
            _dangerComputedVersion = _stateVersion;
        }
        return Board.DangerBuf;
    }

    public void SetIntent(int slotId, BotMoveDirection move, bool placeBomb, bool useActiveItem = false, BotMoveDirection? activeItemDir = null) {
        var activeItemDirResolved = activeItemDir ?? BotMoveDirection.None;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.IntentMove = move;
        s.IntentPlaceBomb = placeBomb;
        s.IntentUseActiveItem = useActiveItem;
        s.IntentActiveItemDir = activeItemDirResolved;
    }

    public void SetIntent(int slotId, BotBattleIntent intent) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.IntentMove = intent.Move;
        s.IntentPlaceBomb = intent.PlaceBomb;
        s.IntentUseActiveItem = intent.UseActiveItem;
        s.IntentActiveItemDir = intent.ActiveItemDir;
    }

    public void ClearIntents() {
        foreach (var s in Slots) {
            s.IntentMove = BotMoveDirection.None;
            s.IntentPlaceBomb = false;
            s.IntentUseActiveItem = false;
            s.IntentActiveItemDir = BotMoveDirection.None;
        }
    }

    // ========================================================================
    // 单步确定性仿真推进（无头高速主入口）
    // ========================================================================
    //
    // 同步推进一帧确定性仿真（虚拟时钟 `nowMs += dtMs`）：
    // 1. 炸弹倒计时推进与服务端 BFS 连锁引爆（含火焰窗口、烧毁旧道具、炸箱揭晓隐藏道具）；
    // 2. 对局超时与延迟结算派发；
    // 3. 受困角色救援/补刀/超时死亡 + 踩火受困判定；
    // 4. 全部受控角色物理移动（像素步进 + 拐角滑动）、吃道具/踩陷阱、碰触受困目标、放泡；
    // 5. 阵营胜负判定（含缓冲期双灭升级平局）。
    //
    // @return 是否已进入 [SimPhase.FINISHED]。
    //
    public bool Step(long dtMs = SimConfig.DefaultTickMs, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return true;
        var clampedDt = Math.Clamp(dtMs, 1L, 200L);
        NowMs += clampedDt;
        ElapsedMs += clampedDt;
        TickCount++;
        InvalidateDangerCache();
        // 1. 炸弹推进与服务端连锁引爆
        AdvanceBombs(sink);
        // 2. 结算延迟到期或对局超时检查
        if (CheckPendingResultOrTimeout(sink)) return true;
        // 3 & 4. 受困/踩火与受控角色物理、交互、放泡
        if (Phase == SimPhase.Running || Phase == SimPhase.PendingResult) {
            StepActorsInternal(clampedDt, sink);
        }
        // 5. 自动阵营胜负判定
        if (Config.EnableAutoOutcome) {
            EvaluateMatchOutcome(sink);
            if (Phase == SimPhase.PendingResult && NowMs >= _resultDispatchAtMs) {
                FinalizeMatch(sink);
            }
        }
        return Phase == SimPhase.Finished;
    }

    //
    // 仅推进角色受困/踩火/物理移动/拾取/放泡步进（用于在线适配层与单步手动测试，不自动推进炸弹时钟）。
    //
    public void StepActorsAt(long nowMs, long dtMs, BattleEventSink? sink = null) {
        var clampedDt = Math.Clamp(dtMs, 1L, 200L);
        this.NowMs = nowMs;
        this.ElapsedMs += clampedDt;
        this.TickCount++;
        InvalidateDangerCache();
        StepActorsInternal(clampedDt, sink);
        if (Config.EnableAutoOutcome) {
            EvaluateMatchOutcome(sink);
            if (Phase == SimPhase.PendingResult && this.NowMs >= _resultDispatchAtMs) {
                FinalizeMatch(sink);
            }
        }
    }

    // 仅推进炸弹倒计时与连锁引爆（供在线层在 intro 锁定期间独立驱动炸弹）。
    public void AdvanceBombsAt(long nowMs, BattleEventSink? sink = null) {
        this.NowMs = nowMs;
        InvalidateDangerCache();
        AdvanceBombs(sink);
    }

    private int EnqueueBombForDetonation(int poolIdx, int chainTail, BattleEventSink? sink) {
        var nextTail = chainTail;
        if (nextTail < _chainIds.Length) {
            var b = _bombPool[poolIdx];
            // 踢/抛滑行中的水泡在客户端处于未激活态（sub_4598AB/sub_459935 置 +192=0），
            // 而 op138 state=0（sub_534B18 -> sub_565E9F）会忽略 +192==0 的水泡；
            // 若在滑行期内被连锁或飞镖提前引爆，必须在入队时先补发 state=1（sub_45976E 恢复 +192=1），
            // 否则水泡将永久滞留场上（正常落地路径已先清 b.isMoving=false，不会触发此分支）。
            // 例外：已截停在固定钉子格的发射泡绝不能补 state=1——sub_534B18 的 state=1 分支会把
            // 其他客户端的飞行泡瞬移到 op139 落点再引爆（与 advanceBombs/onBombHit 同规则；
            // 2026-12-13 日志实证同格第二颗钉子泡被连锁时补发 state=1，墙边多爆一次）。
            if (b.IsMoving && !Board.IsPinTileAt(b.GridRow, b.GridCol)) {
                sink?.OnBombStateChanged(b.Id, b.OwnerSlotId, 1);
            }
            _chainIds[nextTail] = b.Id;
            _chainOwners[nextTail] = b.OwnerSlotId;
            _chainRows[nextTail] = b.GridRow;
            _chainCols[nextTail] = b.GridCol;
            _chainPowers[nextTail] = b.Power;
            nextTail++;
        }
        RemoveBombAtPoolIndex(poolIdx);
        return nextTail;
    }

    private int EnqueueChainedBombsFromOpenCells(int fromOpenIdx, int toOpenIdx, int initialTail, BattleEventSink? sink) {
        var tail = initialTail;
        for (int i = fromOpenIdx, iLimit = toOpenIdx; i < iLimit; i++) {
            var cell = Board.WaveOpenCellAt(i);
            var hitIdx = _bombIndexAtCell[cell];
            if (hitIdx >= 0 && tail < _chainIds.Length) {
                tail = EnqueueBombForDetonation(hitIdx, tail, sink);
            }
        }
        return tail;
    }

    private void DrainChainDetonationQueue(int initialTail, BattleEventSink? sink) {
        var chainEnabled = Config.EnableChainDetonation;
        var chainHead = 0;
        var chainTail = initialTail;
        // Phase 1：BFS 连锁引爆只展开全波水柱并记录首碰阻挡格，不中途拆箱（对齐 CA.exe sub_565E9F）
        while (chainHead < chainTail) {
            var bombId = _chainIds[chainHead];
            var ownerSlot = _chainOwners[chainHead];
            var row = _chainRows[chainHead];
            var col = _chainCols[chainHead];
            var power = _chainPowers[chainHead];
            chainHead++;
            sink?.OnBombStateChanged(bombId, ownerSlot, 0);
            sink?.OnBombExploded(bombId, ownerSlot, row, col, power);
            var prevOpen = Board.WaveOpenCount;
            Board.ExpandExplosionWave(row, col, power, ownerSlot);
            if (chainEnabled && ActiveBombCount > 0) {
                chainTail = EnqueueChainedBombsFromOpenCells(prevOpen, Board.WaveOpenCount, chainTail, sink);
            }
        }
    }

    private void AdvanceBombs(BattleEventSink? sink) {
        if (ActiveBombCount <= 0 && PendingDartCount <= 0) return;
        var chainTail = 0;
        // 0) 到期的飞镖延时引爆（优先入队，若目标泡已被早爆/移除则安全跳过）
        var dIdx = 0;
        while (dIdx < PendingDartCount) {
            if (NowMs < _pendingDartAtMs[dIdx]) {
                dIdx++;
                continue;
            }
            var targetId = _pendingDartBombId[dIdx];
            var targetRow = _pendingDartRow[dIdx];
            var targetCol = _pendingDartCol[dIdx];
            var lastD = --PendingDartCount;
            if (dIdx < lastD) {
                _pendingDartBombId[dIdx] = _pendingDartBombId[lastD];
                _pendingDartRow[dIdx] = _pendingDartRow[lastD];
                _pendingDartCol[dIdx] = _pendingDartCol[lastD];
                _pendingDartAtMs[dIdx] = _pendingDartAtMs[lastD];
            }
            var poolIdx = -1;
            if (targetId != 0xFFFF) {
                for (int k = 0, kLimit = ActiveBombCount; k < kLimit; k++) {
                    if (_bombPool[k].Active && _bombPool[k].Id == targetId && _bombPool[k].State != 0) {
                        poolIdx = k;
                        break;
                    }
                }
            }
            if (poolIdx < 0 && Board.InBounds(targetRow, targetCol)) {
                var cellIdx = _bombIndexAtCell[Board.CellIndex(targetRow, targetCol)];
                if (cellIdx >= 0 && _bombPool[cellIdx].Active && _bombPool[cellIdx].State != 0) {
                    poolIdx = cellIdx;
                }
            }
            if (poolIdx >= 0) {
                chainTail = EnqueueBombForDetonation(poolIdx, chainTail, sink);
            }
        }
        var i = 0;
        while (i < ActiveBombCount) {
            var b = _bombPool[i];
            if (!b.Active) {
                RemoveBombAtPoolIndex(i);
                continue;
            }
            if (NowMs < b.ExpireAtMs) {
                i++;
                continue;
            }
            if (b.IsMoving) {
                b.IsMoving = false;
                b.State = 1;
                b.ExpireAtMs = NowMs + b.LandingFuseMs;
                var hitPin = Board.IsPinTileAt(b.GridRow, b.GridCol);
                // 命中固定钉子格截停引爆的泡在客户端走本地钉子触发（+192 自动补偿激活），
                // 不能向客户端发 state=1（sub_534B18 会把水泡瞬移回未截断的远端墙前落点再引爆）。
                if (!hitPin) {
                    sink?.OnBombStateChanged(b.Id, b.OwnerSlotId, 1);
                }
                // 冲击即爆飞行泡（landingFuseMs == 0）或落地在固定钉子格：同帧紧接引爆
                if (b.LandingFuseMs == 0L || hitPin) {
                    chainTail = EnqueueBombForDetonation(i, chainTail, sink);
                    continue;
                }
                i++;
            } else {
                chainTail = EnqueueBombForDetonation(i, chainTail, sink);
            }
        }
        if (chainTail > 0) {
            Board.BeginExplosionWave();
            DrainChainDetonationQueue(chainTail, sink);
            Board.CommitExplosionWave(NowMs, sink);
            InvalidateDangerCache();
        }
    }

    private bool CheckPendingResultOrTimeout(BattleEventSink? sink) {
        if (Phase == SimPhase.PendingResult) {
            if (NowMs >= _resultDispatchAtMs) {
                FinalizeMatch(sink);
                return true;
            }
            return false;
        }
        if (Phase == SimPhase.Running && Config.MatchTimeoutMs > 0L && ElapsedMs >= Config.MatchTimeoutMs) {
            TriggerMatchOutcome(
                            outcome: SimMatchOutcome.Draw,
                            winnerSlotId: -1,
                            fromDeathReport: false,
                            sink: sink
                        );
            if (Phase == SimPhase.PendingResult && NowMs >= _resultDispatchAtMs) {
                FinalizeMatch(sink);
                return true;
            }
        }
        return Phase == SimPhase.Finished;
    }

    private void StepActorsInternal(long dtMs, BattleEventSink? sink) {
        StepTrappedAndFlamePhase(sink);
        foreach (var slot in Slots) {
            if (!slot.HasSeat || !slot.IsSimulated || !slot.IsAlive) continue;
            StepSingleActorIntent(slot.SlotId, dtMs, sink);
        }
    }

    // 推进弹簧鞋滞空落地（到期时将位置精确归位到目标格中心并触发落地拾取/碰触）。
    private bool CompleteSpringJumpIfDue(SimSlotState slot, BattleEventSink? sink) {
        if (!slot.HasPendingSpringLanding() || NowMs < slot.SpringJumpUntilMs) return false;
        var dstRow = slot.SpringDstRow;
        var dstCol = slot.SpringDstCol;
        var dir = (slot.SpringDir != BotMoveDirection.None ? slot.SpringDir : slot.LastMoveDir);
        slot.ClearSpringJump();
        if (Board.InBounds(dstRow, dstCol)) {
            slot.PosX = dstCol * SimConfig.CellPx;
            slot.PosY = dstRow * SimConfig.CellPx + (SimConfig.CellPx - 1);
            slot.GridRow = dstRow;
            slot.GridCol = dstCol;
        }
        slot.LastMoveDir = dir;
        slot.Action = dir.IdleActionFor(riding: slot.IsRiding);
        slot.MoveRemainderSubPx = 0L;
        ResetPushState(slot);
        HandleGroundInteractions(slot, sink);
        HandleTouchTrappedTargets(slot, sink);
        return true;
    }

    // 检查所有受控角色的弹簧落地、受困态推进（救援/补刀/超时死亡）与水柱命中（护盾优先于下马优先于进泡）。
    public void StepTrappedAndFlamePhase(BattleEventSink? sink = null) {
        foreach (var slot in Slots) {
            if (!slot.HasSeat || !slot.IsSimulated || !slot.IsAlive) continue;
            if (slot.HasPendingSpringLanding()) {
                if (NowMs < slot.SpringJumpUntilMs) {
                    // 弹簧鞋滞空期：对齐 CA.exe sub_46040D / sub_54E4EC，免疫火焰与碰触判定
                    continue;
                }
                CompleteSpringJumpIfDue(slot, sink);
            }
            if (slot.IsTrapped) {
                HandleTrappedActor(slot, sink);
                continue;
            }
            if (Board.IsCellOnFlame(slot.GridRow, slot.GridCol, NowMs)) {
                if (slot.IsShieldActive(NowMs)) {
                    // 对齐 CA.exe CGameStage_CheckFlameHitBomber (0x54C8B3) -> sub_45E998：
                    // 护盾优先级高于骑乘下马；首次挡火后将剩余时长收缩至 shieldFlashMs (1000ms) 并广播破盾闪烁。
                    var rem = slot.ShieldUntilMs - NowMs;
                    if (!slot.ShieldHitTriggered) {
                        slot.ShieldHitTriggered = true;
                        var newRem = Math.Min(rem, slot.ShieldFlashMs);
                        slot.ShieldUntilMs = NowMs + newRem;
                        sink?.OnActorShieldBroken(slot.SlotId, newRem);
                    }
                    continue;
                }
                if (NowMs < slot.DismountInvulnUntilMs) continue;
                if (slot.IsRiding) {
                    DismountActor(slot.SlotId, slot.PosX, slot.PosY, sink: sink);
                    continue;
                }
                var attacker = Board.FlameOwnerAt(slot.GridRow, slot.GridCol, NowMs);
                TrapActor(slot.SlotId, slot.PosX, slot.PosY, attackerSlotId: attacker, sink: sink);
            }
        }
    }

    // 按当前已注入的意图推进单个受控角色的主动道具、放泡、移动、地面交互与碰触受困目标（先在观测格落泡再移动，避免贴边跨格错放）。
    public void StepSingleActorIntent(int slotId, long dtMs, BattleEventSink? sink = null) {
        var slot = Slots.GetOrNull(slotId);
        if (slot is null) return;
        if (!slot.HasSeat || !slot.IsSimulated || !slot.IsAlive) return;
        if (slot.HasPendingSpringLanding()) {
            if (NowMs < slot.SpringJumpUntilMs) {
                slot.MoveRemainderSubPx = 0L;
                ResetPushState(slot);
                return;
            }
            CompleteSpringJumpIfDue(slot, sink);
        }
        if (slot.IsTrapped) {
            if (slot.IntentUseActiveItem && slot.Stats.ActiveItemKind == ActiveItemKind.Needle) {
                TryUseNeedle(slot.SlotId, sink);
            }
            return;
        }
        if (slot.IsRideAnimLocked(NowMs)) {
            slot.MoveRemainderSubPx = 0L;
            ResetPushState(slot);
            return;
        }
        if (slot.IntentUseActiveItem) {
            var itemDir = ((slot.IntentActiveItemDir != BotMoveDirection.None ? slot.IntentActiveItemDir : (slot.IntentMove != BotMoveDirection.None ? slot.IntentMove : slot.LastMoveDir)));
            var whenSubject = slot.Stats.ActiveItemKind;
            if (whenSubject == ActiveItemKind.Shield) {
                TryUseShield(slot.SlotId, sink);
            }
            else if (whenSubject == ActiveItemKind.Spring) {
                if (TryUseSpring(slot.SlotId, itemDir, sink) > 0) {
                    // 起跳瞬间客户端立即由 op 146 state=8 驱动抛物线，本帧不得继续移动或发 UDP Move
                    return;
                }
            }
            else if (whenSubject == ActiveItemKind.Dart) {
                TryUseDart(slot.SlotId, itemDir, sink);
            }
            else {
                ;
            }
        }
        if (slot.IntentPlaceBomb) {
            TryPlaceBotBomb(slot.SlotId, sink);
        }
        var clampedDt = Math.Clamp(dtMs, 1L, 200L);
        var dir = slot.IntentMove;
        int stepPx;
        if (dir == BotMoveDirection.None) {
            slot.MoveRemainderSubPx = 0L;
            stepPx = 0;
        } else {
            // 对齐 CA.exe CGameStage_Update (30ms/tick) + sub_464545 (每 tick 移动 speedLevel px)，避免 px/s 整数舍入漂移
            var pxPerClientTick = (long)(Math.Clamp(slot.Stats.EffectiveSpeedLevel, 1, 12));
            var totalSubPx = slot.MoveRemainderSubPx + pxPerClientTick * clampedDt;
            slot.MoveRemainderSubPx = totalSubPx % SimConfig.ClientTickMs;
            stepPx = (int)((totalSubPx / SimConfig.ClientTickMs));
        }
        ApplyMovement(slot, dir, stepPx, clampedDt, sink);
        HandleGroundInteractions(slot, sink);
        HandleTouchTrappedTargets(slot, sink);
    }

    private void ResetPushState(SimSlotState slot) {
        slot.PushTargetCell = -1;
        slot.PushDir = BotMoveDirection.None;
        slot.PushHoldMs = 0L;
    }

    private void ApplyMovement(SimSlotState slot, BotMoveDirection dir, int stepPx, long dtMs, BattleEventSink? sink) {
        var maxPosX = (Width - 1) * SimConfig.CellPx;
        var maxPosY = (Height - 1) * SimConfig.CellPx + (SimConfig.CellPx - 1);
        var canPassBox = slot.Stats.CanPassBox;
        var moved = false;
        var pushing = false;
        var actualDir = dir;
        if (dir != BotMoveDirection.None) {
            slot.LastMoveDir = dir;
            var remaining = stepPx;
            while (remaining > 0) {
                var chunk = (remaining > SimConfig.MaxSubstepPx ? SimConfig.MaxSubstepPx : remaining);
                remaining -= chunk;
                var curX = slot.PosX;
                var curY = slot.PosY;
                var candX = Math.Clamp((curX + dir.Dx * chunk), SimConfig.MinPosX, maxPosX);
                var candY = Math.Clamp((curY + dir.Dy * chunk), SimConfig.MinPosY, maxPosY);
                if ((candX != curX || candY != curY) && CanOccupy(curX, curY, candX, candY, canPassBox)) {
                    slot.PosX = candX;
                    slot.PosY = candY;
                    actualDir = dir;
                    moved = true;
                } else {
                    var nudgedDir = TryAlignOrNudgeInPlace(slot, dir, chunk, maxPosX, maxPosY, canPassBox)
                                            ?? (!canPassBox ? TryAlignTowardMovableBoxInPlace(slot, dir, chunk, maxPosX, maxPosY) : null);
                    if (nudgedDir != null) {
                        actualDir = nudgedDir;
                        moved = true;
                    } else {
                        break;
                    }
                }
            }
            if (moved) {
                slot.LastMoveDir = actualDir;
                ResetPushState(slot);
            } else {
                slot.MoveRemainderSubPx = 0L;
                pushing = TryPushMovableBox(slot, dir, dtMs, sink);
            }
        } else {
            ResetPushState(slot);
        }
        var riding = slot.IsRiding;
        var action = ((moved ? actualDir.MoveActionFor(riding) : (pushing ? dir.MoveActionFor(riding) : slot.LastMoveDir.IdleActionFor(riding))));
        slot.Action = action;
        slot.GridRow = SimConfig.PixelToGridRow(slot.PosY, Height);
        slot.GridCol = SimConfig.PixelToGridCol(slot.PosX, Width);
        sink?.OnActorMoved(slot.SlotId, slot.PosX, slot.PosY, action);
    }

    //
    // 角色试图沿 `dir` 推动前方可移动箱子但垂直轴略有偏移时，将角色向该箱子所在行/列滑齐，
    // 避免因几像素错位被邻格墙体卡住而无法触发推箱。
    //
    private BotMoveDirection? TryAlignTowardMovableBoxInPlace(SimSlotState slot, BotMoveDirection dir, int stepPx, int maxPosX, int maxPosY) {
        var cell = SimConfig.CellPx;
        var curX = slot.PosX;
        var curY = slot.PosY;
        var curRow = SimConfig.PixelToGridRow(curY, Height);
        var curCol = SimConfig.PixelToGridCol(curX, Width);
        var boxRow = curRow + dir.Dy;
        var boxCol = curCol + dir.Dx;
        if (!CanPushMovableBox(slot.SlotId, boxRow, boxCol, dir) &&
                    !(Board.IsMovableBoxSliding(boxRow, boxCol, NowMs) && CanPushMovableBoxTarget(boxRow, boxCol, dir))) {
            return null;
        }
        if (dir.Dx != 0) {
            var targetY = boxRow * cell + (cell - 1);
            if (curY != targetY) {
                var delta = Math.Clamp((targetY - curY), -stepPx, stepPx);
                var ny = Math.Clamp((curY + delta), SimConfig.MinPosY, maxPosY);
                if (ny != curY && CanOccupy(curX, curY, curX, ny, canPassBox: false)) {
                    slot.PosY = ny;
                    return (ny < curY ? BotMoveDirection.Up : BotMoveDirection.Down);
                }
            }
        } else if (dir.Dy != 0) {
            var targetX = boxCol * cell;
            if (curX != targetX) {
                var delta = Math.Clamp((targetX - curX), -stepPx, stepPx);
                var nx = Math.Clamp((curX + delta), SimConfig.MinPosX, maxPosX);
                if (nx != curX && CanOccupy(curX, curY, nx, curY, canPassBox: false)) {
                    slot.PosX = nx;
                    return (nx < curX ? BotMoveDirection.Left : BotMoveDirection.Right);
                }
            }
        }
        return null;
    }

    //
    // 角色顶住前方可移动箱子时累计蓄力，达 [SimConfig.boxPushHoldMs] 后执行单格推箱位移并触发 [BattleEventSink.onBoxPushed]。
    //
    // @return 是否处于有效推箱蓄力/等待滑行状态（true 时对外保持该方向的步行推箱动画）。
    //
    private bool TryPushMovableBox(SimSlotState slot, BotMoveDirection dir, long dtMs, BattleEventSink? sink) {
        if (slot.Stats.CanPassBox) {
            ResetPushState(slot);
            return false;
        }
        var cell = SimConfig.CellPx;
        var curRow = SimConfig.PixelToGridRow(slot.PosY, Height);
        var curCol = SimConfig.PixelToGridCol(slot.PosX, Width);
        // 必须紧贴且对齐本格，确保角色确实顶在箱子正面上
        if (slot.PosX != curCol * cell || slot.PosY != curRow * cell + (cell - 1)) {
            ResetPushState(slot);
            return false;
        }
        var boxRow = curRow + dir.Dy;
        var boxCol = curCol + dir.Dx;
        if (!Board.InBounds(boxRow, boxCol) || Board.TileKindAt(boxRow, boxCol) != TileKind.MovableBox) {
            ResetPushState(slot);
            return false;
        }
        // 箱子仍在上一推的滑行动画中：保持推箱姿态但不提前发二次推箱，对齐 CA.exe sub_54CABA 像素归位校验
        if (Board.IsMovableBoxSliding(boxRow, boxCol, NowMs)) {
            ResetPushState(slot);
            return CanPushMovableBoxTarget(boxRow, boxCol, dir);
        }
        if (!CanPushMovableBox(slot.SlotId, boxRow, boxCol, dir)) {
            ResetPushState(slot);
            return false;
        }
        var boxCell = Board.CellIndex(boxRow, boxCol);
        if (slot.PushTargetCell == boxCell && slot.PushDir == dir) {
            slot.PushHoldMs += dtMs;
        } else {
            slot.PushTargetCell = boxCell;
            slot.PushDir = dir;
            slot.PushHoldMs = dtMs;
        }
        if (slot.PushHoldMs >= Config.BoxPushHoldMs) {
            var boxSeq = Board.MovableBoxSeqAt(boxRow, boxCol);
            var toRow = boxRow + dir.Dy;
            var toCol = boxCol + dir.Dx;
            var slideUntil = (Config.BoxSlideMs > 0L ? NowMs + Config.BoxSlideMs : 0L);
            Board.OnBoxMoved(
                            fromRow: boxRow,
                            fromCol: boxCol,
                            toRow: toRow,
                            toCol: toCol,
                            slideUntilMs: slideUntil
                        );
            InvalidateDangerCache();
            ResetPushState(slot);
            sink?.OnBoxPushed(slot.SlotId, boxSeq, boxRow, boxCol, toRow, toCol);
        }
        return true;
    }

    //
    // 判定指定槽位此刻能否将 `(boxRow, boxCol)` 处的可移动箱子沿 `dir` 推入下一格
    // （严格对齐 CA.exe `sub_54CABA` + `sub_565CE0`）。
    //
    public bool CanPushMovableBox(int slotId, int boxRow, int boxCol, BotMoveDirection dir) {
        if (dir == BotMoveDirection.None) return false;
        var actor = Slots.GetOrNull(slotId);
        if (actor is null) return false;
        if (!actor.HasSeat || !actor.IsAlive || actor.IsTrapped || actor.Stats.CanPassBox) return false;
        return CanPushMovableBoxFrom(boxRow, boxCol, dir);
    }

    // 判定 `(boxRow, boxCol)` 处的可移动箱子此刻能否沿 `dir` 推入下一格（含未滑行、目标格可入、无泡、无角色占位）。
    public bool CanPushMovableBoxFrom(int boxRow, int boxCol, BotMoveDirection dir) {
        if (dir == BotMoveDirection.None) return false;
        if (!Board.InBounds(boxRow, boxCol)) return false;
        if (Board.TileKindAt(boxRow, boxCol) != TileKind.MovableBox) return false;
        if (Board.MovableBoxSeqAt(boxRow, boxCol) < 0) return false;
        if (Board.IsMovableBoxSliding(boxRow, boxCol, NowMs)) return false;
        return CanPushMovableBoxTarget(boxRow, boxCol, dir);
    }

    private bool CanPushMovableBoxTarget(int boxRow, int boxCol, BotMoveDirection dir) {
        var toRow = boxRow + dir.Dy;
        var toCol = boxCol + dir.Dx;
        if (!Board.CanMovableBoxEnterCell(toRow, toCol)) return false;
        if (HasActiveBombAt(toRow, toCol)) return false;
        if (HasActorOccupyingBoxTarget(toRow, toCol, boxRow, boxCol)) return false;
        return true;
    }

    // 对齐 CA.exe `sub_55E32C`：检查是否有任意存活角色的 40×40 包围盒与推箱目标格重叠（且未与源格重叠）。
    private bool HasActorOccupyingBoxTarget(int toRow, int toCol, int fromRow, int fromCol) {
        var cell = SimConfig.CellPx;
        var dstLeft = toCol * cell;
        var dstRight = dstLeft + cell;
        var dstTop = toRow * cell;
        var dstBottom = dstTop + cell;
        var srcLeft = fromCol * cell;
        var srcRight = srcLeft + cell;
        var srcTop = fromRow * cell;
        var srcBottom = srcTop + cell;
        foreach (var other in Slots) {
            if (!other.HasSeat || !other.IsAlive) continue;
            if (!other.IsSimulated && other.PosX == 0 && other.PosY == 0) {
                if ((other.GridRow != 0 || other.GridCol != 0) && other.GridRow == toRow && other.GridCol == toCol) {
                    return true;
                }
                continue;
            }
            var ox = other.PosX;
            var oyTop = other.PosY - (cell - 1);
            var overlapsSrc = ox < srcRight && ox + cell > srcLeft && oyTop < srcBottom && oyTop + cell > srcTop;
            if (overlapsSrc) continue;
            var overlapsDst = ox < dstRight && ox + cell > dstLeft && oyTop < dstBottom && oyTop + cell > dstTop;
            if (overlapsDst) return true;
        }
        return false;
    }

    private bool IsPassableCell(int row, int col, bool canPassBox) => Board.IsWalkable(row, col) || (canPassBox && Board.IsDestructible(row, col));

    // 检查目标包围盒 `[nextX..nextX+39] × [nextY-39..nextY]` 是否可通行且未新踏入水泡格（全 O(1) 无锁）。
    private bool CanOccupy(int curX, int curY, int nextX, int nextY, bool canPassBox) {
        var cell = SimConfig.CellPx;
        var curMinCol = curX / cell;
        var curMaxCol = (curX + cell - 1) / cell;
        var curMinRow = (curY - (cell - 1)) / cell;
        var curMaxRow = curY / cell;
        var nextMinCol = nextX / cell;
        var nextMaxCol = (nextX + cell - 1) / cell;
        var nextMinRow = (nextY - (cell - 1)) / cell;
        var nextMaxRow = nextY / cell;
        for (int r = nextMinRow, rLimit = nextMaxRow; r <= rLimit; r++) {
            for (int c = nextMinCol, cLimit = nextMaxCol; c <= cLimit; c++) {
                var alreadyInCell = (r >= curMinRow && r <= curMaxRow)&& (c >= curMinCol && c <= curMaxCol);
                if (!IsPassableCell(r, c, canPassBox) && !(alreadyInCell && Board.IsDestructible(r, c))) {
                    return false;
                }
                if (!alreadyInCell && HasActiveBombAt(r, c)) return false;
            }
        }
        return true;
    }

    // 零分配贴边对齐与拐角辅助（直接写入 `slot.posX / posY` 并返回实际滑动方向，失败返回 null）。
    private BotMoveDirection? TryAlignOrNudgeInPlace(SimSlotState slot, BotMoveDirection dir, int stepPx, int maxPosX, int maxPosY, bool canPassBox) {
        var curX = slot.PosX;
        var curY = slot.PosY;
        var cell = SimConfig.CellPx;
        // 1) 缩短步长紧贴墙边
        for (int d = stepPx - 1, dLimit = 1; d >= dLimit; d--) {
            var nx = Math.Clamp((curX + dir.Dx * d), SimConfig.MinPosX, maxPosX);
            var ny = Math.Clamp((curY + dir.Dy * d), SimConfig.MinPosY, maxPosY);
            if ((nx != curX || ny != curY) && CanOccupy(curX, curY, nx, ny, canPassBox)) {
                slot.PosX = nx;
                slot.PosY = ny;
                return dir;
            }
        }
        // 2) 拐角辅助：跨两格时，若其中一格前方通畅则向该格中心滑齐
        if (dir.Dx != 0) {
            var topY = curY - (cell - 1);
            var rem = topY % cell;
            if (rem != 0) {
                var r0 = topY / cell;
                var r1 = curY / cell;
                var targetCol = (curX / cell) + dir.Dx;
                var r0Open = IsPassableCell(r0, targetCol, canPassBox) && !HasActiveBombAt(r0, targetCol);
                var r1Open = IsPassableCell(r1, targetCol, canPassBox) && !HasActiveBombAt(r1, targetCol);
                var targetY = ((r0Open && !r1Open ? r0 * cell + (cell - 1) : (r1Open && !r0Open ? r1 * cell + (cell - 1) : -1)));
                if (targetY >= 0) {
                    var delta = Math.Clamp((targetY - curY), -stepPx, stepPx);
                    var ny = Math.Clamp((curY + delta), SimConfig.MinPosY, maxPosY);
                    if (ny != curY && CanOccupy(curX, curY, curX, ny, canPassBox)) {
                        slot.PosY = ny;
                        return (ny < curY ? BotMoveDirection.Up : BotMoveDirection.Down);
                    }
                }
            }
        } else if (dir.Dy != 0) {
            var rem = curX % cell;
            if (rem != 0) {
                var c0 = curX / cell;
                var c1 = (curX + cell - 1) / cell;
                var targetRow = ((curY - (cell - 1)) / cell) + dir.Dy;
                var c0Open = IsPassableCell(targetRow, c0, canPassBox) && !HasActiveBombAt(targetRow, c0);
                var c1Open = IsPassableCell(targetRow, c1, canPassBox) && !HasActiveBombAt(targetRow, c1);
                var targetX = ((c0Open && !c1Open ? c0 * cell : (c1Open && !c0Open ? c1 * cell : -1)));
                if (targetX >= 0) {
                    var delta = Math.Clamp((targetX - curX), -stepPx, stepPx);
                    var nx = Math.Clamp((curX + delta), SimConfig.MinPosX, maxPosX);
                    if (nx != curX && CanOccupy(curX, curY, nx, curY, canPassBox)) {
                        slot.PosX = nx;
                        return (nx < curX ? BotMoveDirection.Left : BotMoveDirection.Right);
                    }
                }
            }
        }
        return null;
    }

    private void HandleGroundInteractions(SimSlotState slot, BattleEventSink? sink) {
        var r = slot.GridRow;
        var c = slot.GridCol;
        if (!slot.Stats.CannotEatItem) {
            var itemSeq = Board.ItemSeqAt(r, c);
            if (itemSeq >= 0) {
                var itemType = Board.ItemTypeAt(r, c);
                var blockedByVehicleState = itemType >= 0 &&
                                    BattleAttrCatalog.IsVehicleItem(itemType) &&
                                    (slot.IsRiding || NowMs < slot.DismountInvulnUntilMs);
                if (!blockedByVehicleState) {
                    EatGroundItem(slot.SlotId, r, c, itemSeq, itemType, sink);
                }
            }
        }
        if (!slot.Stats.CanPassBox && Board.ObstacleTypeAt(r, c) >= 0) {
            ConsumeObstacle(slot.SlotId, r, c, sink);
        }
    }

    private void HandleTouchTrappedTargets(SimSlotState actor, BattleEventSink? sink) {
        foreach (var target in Slots) {
            if (target.SlotId == actor.SlotId || !target.HasSeat || !target.IsAlive || !target.IsTrapped) continue;
            if (target.PosX == 0 && target.PosY == 0) continue;
            if (Math.Abs(target.PosX - actor.PosX) <= SimConfig.TouchRadiusPx &&
                            Math.Abs(target.PosY - actor.PosY) <= SimConfig.TouchRadiusPx) {
                if (target.TeamId == actor.TeamId) {
                    RescueActor(target.SlotId, saverSlotId: actor.SlotId, x: target.PosX, y: target.PosY, sink: sink);
                } else {
                    KillActor(target.SlotId, killerSlotId: actor.SlotId, sink: sink);
                }
            }
        }
    }

    private void HandleTrappedActor(SimSlotState actor, BattleEventSink? sink) {
        foreach (var other in Slots) {
            if (other.SlotId == actor.SlotId || !other.HasSeat || !other.IsAlive || other.IsTrapped) continue;
            if (other.PosX == 0 && other.PosY == 0) continue;
            if (Math.Abs(other.PosX - actor.PosX) <= SimConfig.TouchRadiusPx &&
                            Math.Abs(other.PosY - actor.PosY) <= SimConfig.TouchRadiusPx) {
                if (other.TeamId == actor.TeamId) {
                    RescueActor(actor.SlotId, saverSlotId: other.SlotId, x: actor.PosX, y: actor.PosY, sink: sink);
                } else {
                    KillActor(actor.SlotId, killerSlotId: other.SlotId, sink: sink);
                }
                return;
            }
        }
        if ((actor.TrappedUntilMs >= 1 && actor.TrappedUntilMs <= NowMs)) {
            KillActor(actor.SlotId, killerSlotId: -1, sink: sink);
        }
    }

    // ========================================================================
    // 权威状态操作接口（供内部逻辑与在线协议适配器共用）
    // ========================================================================
    public void OnBoxDestroyed(int row, int col) {
        Board.OnBoxDestroyed(row, col);
        InvalidateDangerCache();
    }

    public void OnBoxMoved(int fromRow, int fromCol, int toRow, int toCol, long slideUntilMs = 0L, int explicitBoxSeq = -1) {
        Board.OnBoxMoved(fromRow, fromCol, toRow, toCol, slideUntilMs: slideUntilMs, explicitBoxSeq: explicitBoxSeq);
        InvalidateDangerCache();
    }

    public void OnDrill(int row, int col, long? nowMs = null, int ownerSlotId = -1, BattleEventSink? sink = null) {
        var nowMsResolved = nowMs ?? this.NowMs;
        Board.OnDrill(row, col, nowMsResolved, sink, ownerSlotId);
        InvalidateDangerCache();
    }

    public int ExplodeAt(int centerRow, int centerCol, int power, long? nowMs = null, int ownerSlotId = -1, BattleEventSink? sink = null, bool applyChain = false) {
        var nowMsResolved = nowMs ?? this.NowMs;
        Board.BeginExplosionWave();
        Board.ExpandExplosionWave(centerRow, centerCol, power, ownerSlotId);
        if (applyChain && Config.EnableChainDetonation && ActiveBombCount > 0) {
            var chainTail = EnqueueChainedBombsFromOpenCells(0, Board.WaveOpenCount, initialTail: 0, sink: sink);
            if (chainTail > 0) {
                DrainChainDetonationQueue(chainTail, sink);
            }
        }
        var count = Board.CommitExplosionWave(nowMsResolved, sink);
        InvalidateDangerCache();
        return count;
    }

    public void SyncExternalPose(int slotId, int posX, int posY, int action) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.PosX = posX;
        s.PosY = posY;
        s.Action = action;
        s.GridRow = SimConfig.PixelToGridRow(posY, Height);
        s.GridCol = SimConfig.PixelToGridCol(posX, Width);
    }

    public void SyncExternalGrid(int slotId, int row, int col) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.GridRow = row;
        s.GridCol = col;
    }

    public void InitSlotStats(int slotId, int bomberId) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.BomberId = bomberId;
        s.DismountInvulnUntilMs = 0L;
        s.RideAnimLockUntilMs = 0L;
        s.ClearShield();
        s.ClearSpringJump();
        s.Stats = ActorBattleStats.FromBase(BattleAttrCatalog.BomberStats(bomberId));
    }

    public bool IsRiding(int slotId) => Slots.GetOrNull(slotId)?.IsRiding ?? false;

    public bool IsRideAnimLocked(int slotId) => Slots.GetOrNull(slotId)?.IsRideAnimLocked(NowMs) ?? false;

    public bool IsSpringJumping(int slotId) => Slots.GetOrNull(slotId)?.IsSpringJumping(NowMs) ?? false;

    public bool IsShieldActive(int slotId) => Slots.GetOrNull(slotId)?.IsShieldActive(NowMs) ?? false;

    public int VehicleItemType(int slotId) => Slots.GetOrNull(slotId)?.VehicleItemType ?? -1;

    // 同步外部槽位（真人客户端）开启护盾，供服务端 Bot 感知其无敌保护窗。
    public void ActivateExternalShield(int slotId, int itemType = -1) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        if (!s.HasSeat || !s.IsAlive || s.IsTrapped) return;
        var (durationMs, flashMs) = BattleAttrCatalog.ShieldDurationsMs(itemType);
        s.ShieldUntilMs = NowMs + durationMs;
        s.ShieldFlashMs = flashMs;
        s.ShieldHitTriggered = false;
    }

    // 同步外部槽位（真人客户端）护盾受击缩减至闪烁窗。
    public void BreakExternalShield(int slotId) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        if (!s.IsShieldActive(NowMs)) return;
        var rem = s.ShieldUntilMs - NowMs;
        s.ShieldHitTriggered = true;
        s.ShieldUntilMs = NowMs + Math.Min(rem, s.ShieldFlashMs);
    }

    // ========================================================================
    // 主动道具执行：针 (Needle)、盾牌 (Shield)、弹簧鞋 (Spring)、飞镖 (Dart)
    // ========================================================================
    // 受困角色使用自救针脱困（消耗 1 次口袋计数，清受困态并回调 [BattleEventSink.onActorUsedNeedle]）。
    public bool TryUseNeedle(int slotId, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsSimulated || !s.IsAlive || !s.IsTrapped) return false;
        if (s.Stats.ActiveItemKind != ActiveItemKind.Needle) return false;
        if (!s.Stats.ConsumeActiveItem(1)) return false;
        s.IsTrapped = false;
        s.TrappedUntilMs = 0L;
        s.Action = s.LastMoveDir.IdleActionFor(riding: false);
        ResetPushState(s);
        sink?.OnActorUsedNeedle(slotId, s.PosX, s.PosY);
        return true;
    }

    // 激活护盾（消耗 1 次口袋计数，开启 2000ms 无敌与 1000ms 受击闪烁窗，对齐 CA.exe `sub_45E923`）。
    public bool TryUseShield(int slotId, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsSimulated || !s.IsAlive || s.IsTrapped) return false;
        if (s.IsRideAnimLocked(NowMs) || s.IsSpringJumping(NowMs) || s.IsShieldActive(NowMs)) return false;
        if (s.Stats.ActiveItemKind != ActiveItemKind.Shield) return false;
        var itemType = s.Stats.ActiveItemType;
        if (!s.Stats.ConsumeActiveItem(1)) return false;
        var (durationMs, flashMs) = BattleAttrCatalog.ShieldDurationsMs(itemType);
        s.ShieldUntilMs = NowMs + durationMs;
        s.ShieldFlashMs = flashMs;
        s.ShieldHitTriggered = false;
        sink?.OnActorShieldActivated(slotId, durationMs);
        return true;
    }

    //
    // 计算从 `(fromRow, fromCol)` 沿 `dir` 使用弹簧鞋可跨越的障碍格数（`1..3`，`0` 表示不可跳跃）。
    // 严格对齐 CA.exe `sub_4660E6`：跳过连续 `1..min(3, maxCharges)` 个障碍格
    // （墙/箱/铁丝网/活跃水泡/地面陷阱），落在紧随其后的首个界内空地（walkable、无泡、无陷阱）。
    //
    public int ComputeSpringJumpCount(int fromRow, int fromCol, BotMoveDirection dir, int maxCharges) {
        if (dir == BotMoveDirection.None || maxCharges <= 0) return 0;
        if (!Board.InBounds(fromRow, fromCol)) return 0;
        var limit = Math.Min(maxCharges, 3);
        for (int step = 1, stepLimit = (limit + 1); step <= stepLimit; step++) {
            var r = fromRow + dir.Dy * step;
            var c = fromCol + dir.Dx * step;
            if (!Board.InBounds(r, c)) return 0;
            var isObstacle = !Board.IsWalkable(r, c) || HasActiveBombAt(r, c) || Board.ObstacleTypeAt(r, c) >= 0;
            if (!isObstacle) {
                return step - 1;
            }
            if (step > limit) return 0;
        }
        return 0;
    }

    //
    // 触发弹簧鞋跳跃（消耗 `jumpCount` 次口袋计数，进入与 CA.exe `sub_45D572`/`sub_45D1D9` 等价的抛物线滞空态）。
    //
    // @return 跨越的障碍格数（`1..3`），失败返回 `0`。
    //
    public int TryUseSpring(int slotId, BotMoveDirection dir, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished || dir == BotMoveDirection.None) return 0;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return 0;
        if (!s.HasSeat || !s.IsSimulated || !s.IsAlive || s.IsTrapped) return 0;
        if (s.IsRiding || s.IsRideAnimLocked(NowMs) || s.IsSpringJumping(NowMs)) return 0;
        if (s.Stats.ActiveItemKind != ActiveItemKind.Spring || s.Stats.ActiveItemCount <= 0) return 0;
        var jumpCount = ComputeSpringJumpCount(s.GridRow, s.GridCol, dir, s.Stats.ActiveItemCount);
        if (jumpCount <= 0) return 0;
        var dstRow = s.GridRow + dir.Dy * (jumpCount + 1);
        var dstCol = s.GridCol + dir.Dx * (jumpCount + 1);
        if (!s.Stats.ConsumeActiveItem(jumpCount)) return 0;
        var fromX = s.PosX;
        var fromY = s.PosY;
        var dstX = dstCol * SimConfig.CellPx;
        var dstY = dstRow * SimConfig.CellPx + (SimConfig.CellPx - 1);
        var distPx = Math.Max(Math.Abs(dstX - fromX), Math.Abs(dstY - fromY));
        // 对齐 CA.exe sub_45D1D9 (每 30ms 推进 7px) 与 sub_45D572 (UP 方向额外 2 帧弧度补偿)
        var baseTicks = Math.Max(((distPx + 6) / 7), 1);
        var totalTicks = (dir == BotMoveDirection.Up ? baseTicks + 2 : baseTicks);
        var durationMs = totalTicks * SimConfig.ClientTickMs;
        s.LastMoveDir = dir;
        s.Action = SpringActionBase + dir.DirIndex;
        s.SpringDstRow = dstRow;
        s.SpringDstCol = dstCol;
        s.SpringDir = dir;
        s.SpringJumpUntilMs = NowMs + durationMs;
        s.MoveRemainderSubPx = 0L;
        ResetPushState(s);
        sink?.OnActorSpringJumped(slotId, fromX, fromY, dstRow, dstCol, jumpCount, dir.DirIndex);
        return jumpCount;
    }

    //
    // 发射飞镖（消耗 1 次口袋计数，沿 `dir` 逐格扫描至首个活跃水泡或阻挡墙/箱，对齐 CA.exe `sub_465EC8`）。
    // - 飞镖穿过空地、草丛与铁丝网（`BARBED_WIRE`）；遇 `WALL`/`BOX`/`MOVABLE_BOX` 截断；
    // - 命中活跃水泡时按 `delayMs = 1200 * rangePx / 1000` 排程引爆；
    // - 触发 [BattleEventSink.onActorThrewDart] 供在线层广播 S→C op 147 飞行动画。
    //
    // @return 是否成功发射。
    //
    public bool TryUseDart(int slotId, BotMoveDirection dir, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished || dir == BotMoveDirection.None) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsSimulated || !s.IsAlive || s.IsTrapped) return false;
        if (s.IsRideAnimLocked(NowMs) || s.IsSpringJumping(NowMs)) return false;
        if (NowMs - s.LastDartAtMs < Config.DartCooldownMs) return false;
        if (s.Stats.ActiveItemKind != ActiveItemKind.Dart) return false;
        if (!s.Stats.ConsumeActiveItem(1)) return false;
        var startRow = s.GridRow;
        var startCol = s.GridCol;
        var startX = startCol * SimConfig.CellPx;
        var startY = (startRow + 1) * SimConfig.CellPx;
        var rangePx = SimConfig.CellPx;
        var hitBombId = -1;
        var hitRow = -1;
        var hitCol = -1;
        var r = startRow;
        var c = startCol;
        while (true) {
            r += dir.Dy;
            c += dir.Dx;
            if (!Board.InBounds(r, c)) break;
            var bIdx = _bombIndexAtCell[Board.CellIndex(r, c)];
            if (bIdx >= 0) {
                var b = _bombPool[bIdx];
                if (b.Active && b.State != 0) {
                    hitBombId = b.Id;
                    hitRow = r;
                    hitCol = c;
                    break;
                }
            }
            // 对齐 CA.exe sub_560803：墙与箱子挡住飞镖；铁丝网 (BARBED_WIRE) 与草丛允许飞镖穿透
            var kind = Board.TileKindAt(r, c);
            if (kind.BlocksFlame()) break;
            rangePx += SimConfig.CellPx;
        }
        var delayMs = (hitBombId >= 0 ? Math.Max((1200 * rangePx / 1000), 0) : 0);
        if (hitBombId >= 0 && PendingDartCount < MaxPendingDarts) {
            var idx = PendingDartCount++;
            _pendingDartBombId[idx] = hitBombId;
            _pendingDartRow[idx] = hitRow;
            _pendingDartCol[idx] = hitCol;
            _pendingDartAtMs[idx] = NowMs + delayMs;
        }
        s.LastDartAtMs = NowMs;
        s.LastMoveDir = dir;
        sink?.OnActorThrewDart(slotId, startX, startY, dir.DirIndex, rangePx, hitBombId, delayMs);
        return true;
    }

    public ActorBattleStats? ApplyItemToSlot(int slotId, int itemType) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return null;
        if (itemType >= 0) {
            s.Stats.ApplyItem(itemType);
        }
        return s.Stats.Copy();
    }

    public void SetRiding(int slotId, bool riding, int vehicleItemType = -1) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return;
        s.Stats.VehicleItemType = (riding ? vehicleItemType : -1);
        if (!riding) {
            s.DismountInvulnUntilMs = 0L;
            s.RideAnimLockUntilMs = 0L;
        }
    }

    public bool DismountActor(int slotId, int x = -1, int y = -1, long? invulnMs = null, long? lockMs = null, BattleEventSink? sink = null) {
        var invulnMsResolved = invulnMs ?? Config.DismountInvulnMs;
        var lockMsResolved = lockMs ?? Config.DismountLockMs;
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsAlive || !s.IsRiding) return false;
        s.Stats.VehicleItemType = -1;
        s.DismountInvulnUntilMs = (invulnMsResolved > 0L ? NowMs + invulnMsResolved : 0L);
        s.RideAnimLockUntilMs = (lockMsResolved > 0L ? NowMs + lockMsResolved : 0L);
        s.MoveRemainderSubPx = 0L;
        ResetPushState(s);
        s.Action = s.LastMoveDir.IdleActionFor(riding: false);
        var dx = (x >= 0 ? x : s.PosX);
        var dy = (y >= 0 ? y : s.PosY);
        sink?.OnActorDismounted(slotId, dx, dy);
        return true;
    }

    public int TryPlaceBotBomb(int slotId, BattleEventSink? sink = null) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return -1;
        if (Phase == SimPhase.Finished || !s.HasSeat || !s.IsAlive || s.IsTrapped) return -1;
        if (s.IsRideAnimLocked(NowMs)) return -1;
        if (NowMs - s.LastBombAtMs < Config.MinBombCooldownMs) return -1;
        if (_activeBombsBySlot[slotId] >= s.Stats.BombCapacity) return -1;
        var token = PlaceBotBomb(slotId, s.GridRow, s.GridCol, s.Stats.BombPower, sink);
        if (token >= 0) {
            s.LastBombAtMs = NowMs;
        }
        return token;
    }

    public int PlaceBotBomb(int slotId, int row, int col, int power = 1, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return -1;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return -1;
        if (!s.HasSeat || !s.IsSimulated || !s.IsAlive || s.IsTrapped) return -1;
        if (s.IsRideAnimLocked(NowMs)) return -1;
        if (!Board.InBounds(row, col) || !Board.IsWalkable(row, col)) return -1;
        if (HasActiveBombAt(row, col)) return -1;
        if (ActiveBombCount >= _bombPool.Length && !EnsureBombCapacity()) return -1;
        var effPower = Math.Clamp(power, 1, 15);
        var bombId = AllocateBombId();
        if (bombId < 0) return -1;
        AddBombInternal(
                    bombId: bombId,
                    ownerSlotId: slotId,
                    row: row,
                    col: col,
                    power: effPower,
                    expireAtMs: NowMs + Config.BombFuseMs,
                    landingFuseMs: Config.DefaultLandingFuseMs,
                    isMoving: false,
                    isRemote: false,
                    isSpecial: false
                );
        sink?.OnBombPlaced(slotId, bombId, row, col, effPower);
        return bombId;
    }

    //
    // 登记发射型水泡（如坦克炮泡 / `C→S op 106 bombFlags & 0x20`）：
    // - 沿 `origin -> landing` 检查首个固定钉子格（[SimBoard.findFirstPinTileOnRay]）：
    // - 命中钉子格：落点截断至 `(pinRow, pinCol)`，登记为 `isMoving = true`、`landingFuseMs = 0L`，
    // 飞行耗时为 [estimateClientLaunchedBombPinHitMs] + `pinFallbackMarginMs`，到点由 [advanceBombs]
    // 直接引爆（跳过 `state=1` 避免客户端瞬移回远端墙前落点）；
    // - 未命中钉子格：落点为 `(landingRow, landingCol)`；
    // - `deferLandingActivationToCaller == false`（默认，供纯仿真与服务端 Bot 使用）：
    // 登记为 `isMoving = true`，飞行 `activationDelayMs` 后由 [advanceBombs] 触发
    // `onBombStateChanged(id, owner, 1)` 落地激活，并续命 `(totalFuseMs - activationDelayMs).coerceAtLeast(0L)`
    // 保证总引信仍为 `totalFuseMs`；
    // - `deferLandingActivationToCaller == true`（在线真人客户端路径，沿用独立 `op 138 state=1` 排程）：
    // 按 `isMoving = false`、`isSpecial = true` 登记，总引信 `totalFuseMs`，由调用方自行排程落地激活。
    //
    public SimBomb? RegisterLaunchedBomb(int bombId, int ownerSlotId, int originRow, int originCol, int landingRow, int landingCol, int power = 1, long? totalFuseMs = null, long? activationDelayMs = null, long pinFallbackMarginMs = 0L, bool deferLandingActivationToCaller = false) {
        var totalFuseMsResolved = totalFuseMs ?? Config.BombFuseMs;
        var activationDelayMsResolved = activationDelayMs ?? Config.LaunchedBombActivationDelayMs;
        var effPower = Math.Max(power, 1);
        var effTotalFuseMs = Math.Max(totalFuseMsResolved, 0L);
        var hitPacked = Board.FindFirstPinTileOnRay(originRow, originCol, landingRow, landingCol);
        if (hitPacked < 0) {
            // 真实客户端的情况，等它自己上报
            if (deferLandingActivationToCaller) {
                return RegisterBomb(
                                    bombId: bombId,
                                    ownerSlotId: ownerSlotId,
                                    row: landingRow,
                                    col: landingCol,
                                    power: effPower,
                                    fuseMs: effTotalFuseMs,
                                    isMoving: false,
                                    isRemote: false,
                                    isSpecial: true
                                );
            }
            var flightMs = Math.Max(activationDelayMsResolved, 0L);
            var remainingLandingFuseMs = Math.Max((effTotalFuseMs - flightMs), 0L);
            return RegisterBomb(
                            bombId: bombId,
                            ownerSlotId: ownerSlotId,
                            row: landingRow,
                            col: landingCol,
                            power: effPower,
                            fuseMs: flightMs,
                            landingFuseMs: remainingLandingFuseMs,
                            isMoving: true,
                            isRemote: false,
                            isSpecial: true
                        );
        }
        var pinRow = hitPacked >>> 16;
        var pinCol = hitPacked & 0xFFFF;
        var clientHitMs = EstimateClientLaunchedBombPinHitMs(
                    originRow: originRow,
                    originCol: originCol,
                    landingRow: landingRow,
                    landingCol: landingCol,
                    pinRow: pinRow,
                    pinCol: pinCol
                );
        var travelMs = clientHitMs + Math.Max(pinFallbackMarginMs, 0L);
        return RegisterBomb(
                    bombId: bombId,
                    ownerSlotId: ownerSlotId,
                    row: pinRow,
                    col: pinCol,
                    power: effPower,
                    fuseMs: travelMs,
                    landingFuseMs: 0L,
                    isMoving: true,
                    isRemote: false,
                    isSpecial: true
                );
    }

    // 通用放泡登记（供在线真人/脚本/怪物水泡共用）。
    public SimBomb? RegisterBomb(int bombId, int ownerSlotId, int row, int col, int power = 1, long? fuseMs = null, long? landingFuseMs = null, bool isMoving = false, bool isRemote = false, bool isSpecial = false, long expireAtOverrideMs = -1L) {
        var fuseMsResolved = fuseMs ?? Config.BombFuseMs;
        var landingFuseMsResolved = landingFuseMs ?? Config.DefaultLandingFuseMs;
        // 移除同 ID 旧泡防止重复
        for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
            if (_bombPool[i].Id == bombId) {
                RemoveBombAtPoolIndex(i);
                break;
            }
        }
        if (ActiveBombCount >= _bombPool.Length && !EnsureBombCapacity()) return null;
        var expireAt = (expireAtOverrideMs >= 0L ? expireAtOverrideMs : NowMs + Math.Max(fuseMsResolved, 0L));
        return AddBombInternal(
                    bombId: bombId,
                    ownerSlotId: ownerSlotId,
                    row: row,
                    col: col,
                    power: Math.Max(power, 1),
                    expireAtMs: expireAt,
                    landingFuseMs: landingFuseMsResolved,
                    isMoving: isMoving,
                    isRemote: isRemote,
                    isSpecial: isSpecial
                );
    }

    private bool EnsureBombCapacity() {
        var current = _bombPool.Length;
        if (current >= MaxActiveBombs) return false;
        var newCap = Math.Min((current * 2), MaxActiveBombs);
        _bombPool = Enumerable.Range(0, newCap).Select(idx => (idx < current ? _bombPool[idx] : new SimBomb())).ToArray();
        _chainRows = new int[newCap];
        _chainCols = new int[newCap];
        _chainPowers = new int[newCap];
        _chainOwners = new int[newCap];
        _chainIds = new int[newCap];
        return true;
    }

    private SimBomb AddBombInternal(int bombId, int ownerSlotId, int row, int col, int power, long expireAtMs, long landingFuseMs, bool isMoving, bool isRemote, bool isSpecial) {
        var idx = ActiveBombCount++;
        var b = _bombPool[idx];
        b.Active = true;
        b.Id = bombId;
        b.OwnerSlotId = ownerSlotId;
        b.GridRow = row;
        b.GridCol = col;
        b.Power = power;
        b.ExpireAtMs = (!isMoving && !isSpecial && Board.IsPinTileAt(row, col) ? NowMs : expireAtMs);
        b.LandingFuseMs = landingFuseMs;
        b.IsMoving = isMoving;
        b.IsRemote = isRemote;
        b.IsSpecial = isSpecial;
        b.State = -1;
        if (Board.InBounds(row, col)) {
            _bombIndexAtCell[Board.CellIndex(row, col)] = idx;
        }
        if ((ownerSlotId >= 0 && ownerSlotId < DomainConstants.MaxSessionSlots)) {
            _activeBombsBySlot[ownerSlotId]++;
        }
        InvalidateDangerCache();
        return b;
    }

    public SimBomb? RemoveBombByIdOrCell(int bombId, int row, int col) {
        var foundIdx = -1;
        if (bombId != 0xFFFF) {
            for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
                if (_bombPool[i].Active && _bombPool[i].Id == bombId && _bombPool[i].State != 0) {
                    foundIdx = i;
                    break;
                }
            }
        }
        if (foundIdx < 0 && Board.InBounds(row, col)) {
            var cellIdx = _bombIndexAtCell[Board.CellIndex(row, col)];
            if (cellIdx >= 0 && _bombPool[cellIdx].Active && _bombPool[cellIdx].State != 0) {
                foundIdx = cellIdx;
            }
        }
        if (foundIdx < 0) return null;
        var copy = _bombPool[foundIdx].Copy().Apply(it => {
        it.Active = false;
        it.State = 0;
            });
        RemoveBombAtPoolIndex(foundIdx);
        return copy;
    }

    public bool MoveBomb(int bombId, int toRow, int toCol, long moveDurationMs, long? nowMs = null) {
        var nowMsResolved = nowMs ?? this.NowMs;
        for (int i = 0, iLimit = ActiveBombCount; i < iLimit; i++) {
            var b = _bombPool[i];
            if (b.Active && b.Id == bombId) {
                var oldRow = b.GridRow;
                var oldCol = b.GridCol;
                if (Board.InBounds(oldRow, oldCol)) {
                    var oldCell = Board.CellIndex(oldRow, oldCol);
                    if (_bombIndexAtCell[oldCell] == i) {
                        _bombIndexAtCell[oldCell] = FindRemainingBombAtCell(oldRow, oldCol, excludeIdx: i);
                    }
                }
                b.GridRow = toRow;
                b.GridCol = toCol;
                b.IsMoving = true;
                b.State = -1;
                b.ExpireAtMs = nowMsResolved + Math.Clamp(moveDurationMs, 0L, 10_000L);
                if (Board.InBounds(toRow, toCol)) {
                    _bombIndexAtCell[Board.CellIndex(toRow, toCol)] = i;
                }
                InvalidateDangerCache();
                return true;
            }
        }
        return false;
    }

    private void RemoveBombAtPoolIndex(int idx) {
        var removed = _bombPool[idx];
        var removedRow = removed.GridRow;
        var removedCol = removed.GridCol;
        var removedOwner = removed.OwnerSlotId;
        removed.Clear();
        var lastIdx = --ActiveBombCount;
        if (idx < lastIdx) {
            var swapped = _bombPool[lastIdx];
            _bombPool[lastIdx] = removed;
            _bombPool[idx] = swapped;
            if (Board.InBounds(swapped.GridRow, swapped.GridCol)) {
                var swappedCell = Board.CellIndex(swapped.GridRow, swapped.GridCol);
                if (_bombIndexAtCell[swappedCell] == lastIdx) {
                    _bombIndexAtCell[swappedCell] = idx;
                }
            }
        }
        if (Board.InBounds(removedRow, removedCol)) {
            var cell = Board.CellIndex(removedRow, removedCol);
            if (_bombIndexAtCell[cell] == idx || _bombIndexAtCell[cell] == lastIdx) {
                _bombIndexAtCell[cell] = FindRemainingBombAtCell(removedRow, removedCol, excludeIdx: -1);
            }
        }
        if ((removedOwner >= 0 && removedOwner < DomainConstants.MaxSessionSlots)&& _activeBombsBySlot[removedOwner] > 0) {
            _activeBombsBySlot[removedOwner]--;
        }
        InvalidateDangerCache();
    }

    private int FindRemainingBombAtCell(int row, int col, int excludeIdx) {
        for (int k = 0, kLimit = ActiveBombCount; k < kLimit; k++) {
            if (k == excludeIdx) continue;
            var b = _bombPool[k];
            if (b.Active && b.GridRow == row && b.GridCol == col) return k;
        }
        return -1;
    }

    public int EatGroundItem(int slotId, int row, int col, int itemSeq, int itemType, BattleEventSink? sink = null) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return -2;
        var wasRiding = s.IsRiding;
        var removedType = Board.RemoveGroundItemAt(row, col, itemSeq: itemSeq);
        var effectiveType = ((itemType >= 0 ? itemType : (removedType >= 0 ? removedType : Board.ResolveItemType(itemSeq))));
        // 只有「真的把东西从这一格拿了下来」才生效（注意 `-1` 表示确实移除了类型未知的道具，仅 `-2` = 未命中）：
        // 客户端 CGameMsgCache::0x00539B63 发出 op 110 后会置 `+20 = 1` 不会单端周期重发，
        // 但多端/Bot 并发抢吃同一格、道具被火焰/推箱销毁后的迟到上报、或重放/改包重复发 op 110
        // 仍会导致同一格重复触发；此时格子已空（`ITEM_NOT_FOUND`），只回显 op 143、不再加属性也不再记事件。
        // ⚠️ 不能按 itemSeq 去重：动态序号 600..999 被回收后会合法地再次出现（见
        // BattleSession.allocateDynamicItemSeq 的跳过占用逻辑），按序号去重会挡掉真实的拾取。
        if (removedType == SimBoard.ItemNotFound) return effectiveType;
        var isVehicle = effectiveType >= 0 && BattleAttrCatalog.IsVehicleItem(effectiveType);
        if (effectiveType >= 0 && !(isVehicle && wasRiding)) {
            s.Stats.ApplyItem(effectiveType);
        }
        if (effectiveType >= 0 &&
                    !(isVehicle && wasRiding) &&
                    (itemSeq >= 0 && itemSeq <= SimSlotState.MaxCitemmanSeq)&&
                    BattleAttrCatalog.IsDroppableOnDeath(effectiveType)) {
            InvalidateEatenItemSeq(itemSeq);
            s.RecordEatenItem(itemSeq, effectiveType);
        }
        sink?.OnItemPicked(slotId, row, col, itemSeq, effectiveType);
        if (isVehicle && !wasRiding) {
            if (s.IsSimulated && Board.InBounds(row, col)) {
                s.PosX = col * SimConfig.CellPx;
                s.PosY = row * SimConfig.CellPx + (SimConfig.CellPx - 1);
                s.GridRow = row;
                s.GridCol = col;
            }
            s.MoveRemainderSubPx = 0L;
            s.Action = s.LastMoveDir.IdleActionFor(riding: true);
            s.RideAnimLockUntilMs = (Config.MountLockMs > 0L ? NowMs + Config.MountLockMs : 0L);
        }
        return effectiveType;
    }

    public bool ConsumeObstacle(int slotId, int row, int col, BattleEventSink? sink = null) {
        if (!(slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) return false;
        Board.RemoveObstacle(row, col);
        sink?.OnObstacleConsumed(slotId, row, col);
        return true;
    }

    public bool TrapActor(int slotId, int x = -1, int y = -1, int attackerSlotId = -1, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsAlive || s.IsTrapped) return false;
        s.IsTrapped = true;
        s.TrappedUntilMs = NowMs + Config.TrappedTimeoutMs;
        s.Stats.VehicleItemType = -1;
        s.DismountInvulnUntilMs = 0L;
        s.RideAnimLockUntilMs = 0L;
        s.ClearShield();
        s.ClearSpringJump();
        ResetPushState(s);
        var tx = (x >= 0 ? x : s.PosX);
        var ty = (y >= 0 ? y : s.PosY);
        sink?.OnActorTrapped(slotId, tx, ty, attackerSlotId);
        return true;
    }

    public bool RescueActor(int slotId, int saverSlotId = -1, int x = -1, int y = -1, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsAlive || !s.IsTrapped) return false;
        s.IsTrapped = false;
        s.TrappedUntilMs = 0L;
        var rx = (x >= 0 ? x : s.PosX);
        var ry = (y >= 0 ? y : s.PosY);
        sink?.OnActorRescued(slotId, saverSlotId, rx, ry);
        return true;
    }

    public bool KillActor(int slotId, int killerSlotId = -1, BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || !s.IsAlive) return false;
        s.IsAlive = false;
        s.IsTrapped = false;
        s.TrappedUntilMs = 0L;
        s.Stats.VehicleItemType = -1;
        s.Stats.ClearActiveItem();
        s.DismountInvulnUntilMs = 0L;
        s.RideAnimLockUntilMs = 0L;
        s.ClearShield();
        s.ClearSpringJump();
        ResetPushState(s);
        DropEatenItemsOnDeath(s, sink);
        sink?.OnActorDied(slotId, killerSlotId);
        if (Config.EnableAutoOutcome) {
            EvaluateMatchOutcome(sink);
        }
        return true;
    }

    // 使全部槽位中同 `itemSeq` 的已吃记录失效（动态池 600..999 序号被新道具复用覆写时调用）。
    public void InvalidateEatenItemSeq(int itemSeq) {
        if (!(itemSeq >= 0 && itemSeq <= SimSlotState.MaxCitemmanSeq)) return;
        foreach (var s in Slots) {
            s.RemoveEatenItemSeq(itemSeq);
        }
    }

    // 取出并清空 [slotId] 最近一次阵亡产生的爆落道具列表；供在线广播层组装 `S→C op 146 state=4`。
    public IReadOnlyList<SimDeathDropEntry> DrainDeathDrops(int slotId) {
        var s = Slots.GetOrNull(slotId);
        if (s is null) return [];
        var n = s.DeathDropCount;
        if (n <= 0) return [];
        var output = new List<SimDeathDropEntry>(n);
        for (int i = 0, iLimit = n; i < iLimit; i++) {
            output.Add(new SimDeathDropEntry(itemSeq: s.DeathDropSeqs[i], itemType: s.DeathDropTypes[i], row: s.DeathDropRows[i], col: s.DeathDropCols[i]));
        }
        s.ClearDeathDrops();
        return output;
    }

    private int NextDropRand15() {
        _dropRngState = _dropRngState * 214013 + 2531011;
        return (_dropRngState >>> 16) & 0x7FFF;
    }

    private bool IsValidDeathDropCell(int row, int col, int deathRow, int deathCol) {
        if (!Board.InBounds(row, col)) return false;
        if (row == deathRow && col == deathCol) return false;
        if (!Board.IsWalkable(row, col)) return false;
        if (Board.ItemSeqAt(row, col) >= 0) return false;
        if (Board.ObstacleTypeAt(row, col) >= 0) return false;
        if (HasActiveBombAt(row, col)) return false;
        return true;
    }

    //
    // 对齐 CA.exe `sub_65EBF1` + `sub_537142`：
    // 1. 洗牌死者本局吃过的可爆落道具并按 [SimConfig.deathDropPercent] 抽样；
    // 2. 收集全盘合法空地板格（排除死者当前格、墙/箱、已有道具/障碍/水泡格）并洗牌；
    // 3. 写回 [SimBoard] 地面道具池并缓存至 [SimSlotState.deathDropSeqs] 供在线广播，同时清空已吃记录。
    //
    private void DropEatenItemsOnDeath(SimSlotState s, BattleEventSink? sink) {
        s.ClearDeathDrops();
        var totalEaten = s.EatenItemCount;
        if (!Config.EnableDeathItemDrop || Config.DeathDropPercent <= 0 || totalEaten <= 0) {
            s.ClearEatenItems();
            return;
        }
        var seqs = s.EatenItemSeqs;
        var types = s.EatenItemTypes;
        for (int i = totalEaten - 1, iLimit = 1; i >= iLimit; i--) {
            var j = NextDropRand15() % (i + 1);
            if (i != j) {
                var tmpSeq = seqs[i];
                seqs[i] = seqs[j];
                seqs[j] = tmpSeq;
                var tmpType = types[i];
                types[i] = types[j];
                types[j] = tmpType;
            }
        }
        var dropPct = Math.Clamp(Config.DeathDropPercent, 0, 100);
        var selectedCount = 0;
        for (int i = 0, iLimit = totalEaten; i < iLimit; i++) {
            if (dropPct >= 100 || (NextDropRand15() % 100) < dropPct) {
                if (selectedCount != i) {
                    seqs[selectedCount] = seqs[i];
                    types[selectedCount] = types[i];
                }
                selectedCount++;
            }
        }
        if (selectedCount <= 0) {
            s.ClearEatenItems();
            return;
        }
        var deathRow = s.GridRow;
        var deathCol = s.GridCol;
        var candCount = 0;
        for (int r = 0, rLimit = Height; r < rLimit; r++) {
            for (int c = 0, cLimit = Width; c < cLimit; c++) {
                if (IsValidDeathDropCell(r, c, deathRow, deathCol)) {
                    _dropCandidateRows[candCount] = r;
                    _dropCandidateCols[candCount] = c;
                    candCount++;
                }
            }
        }
        if (candCount <= 0) {
            s.ClearEatenItems();
            return;
        }
        var dropLimit = Math.Min(Math.Min(selectedCount, candCount), 255);
        for (int i = 0, iLimit = dropLimit; i < iLimit; i++) {
            var j = i + (NextDropRand15() % (candCount - i));
            if (i != j) {
                var tmpR = _dropCandidateRows[i];
                _dropCandidateRows[i] = _dropCandidateRows[j];
                _dropCandidateRows[j] = tmpR;
                var tmpC = _dropCandidateCols[i];
                _dropCandidateCols[i] = _dropCandidateCols[j];
                _dropCandidateCols[j] = tmpC;
            }
        }
        for (int i = 0, iLimit = dropLimit; i < iLimit; i++) {
            var itemSeq = seqs[i];
            var itemType = types[i];
            var row = _dropCandidateRows[i];
            var col = _dropCandidateCols[i];
            if (Board.AddGroundItem(itemSeq, row, col, itemType, NowMs)) {
                var outIdx = s.DeathDropCount++;
                s.DeathDropSeqs[outIdx] = itemSeq;
                s.DeathDropTypes[outIdx] = itemType;
                s.DeathDropRows[outIdx] = row;
                s.DeathDropCols[outIdx] = col;
                sink?.OnItemDropped(s.SlotId, itemSeq, itemType, row, col);
            }
        }
        s.ClearEatenItems();
    }

    public bool ReviveActor(int slotId) {
        if (Phase != SimPhase.Running) return false;
        var s = Slots.GetOrNull(slotId);
        if (s is null) return false;
        if (!s.HasSeat || s.IsAlive) return false;
        s.IsAlive = true;
        s.IsTrapped = false;
        s.TrappedUntilMs = 0L;
        s.Stats.VehicleItemType = -1;
        s.Stats.ClearActiveItem();
        s.DismountInvulnUntilMs = 0L;
        s.RideAnimLockUntilMs = 0L;
        s.ClearShield();
        s.ClearSpringJump();
        ResetPushState(s);
        s.ClearEatenItems();
        s.ClearDeathDrops();
        return true;
    }

    public void EvaluateMatchOutcome(BattleEventSink? sink = null) {
        if (Phase == SimPhase.Finished) return;
        var seatedCount = 0;
        var distinctTeamCount = 0;
        var firstTeam = int.MinValue;
        var aliveTeamCount = 0;
        var aliveTeamId = int.MinValue;
        var aliveTeamFirstSlot = -1;
        foreach (var s in Slots) {
            if (!s.HasSeat) continue;
            seatedCount++;
            if (distinctTeamCount == 0) {
                firstTeam = s.TeamId;
                distinctTeamCount = 1;
            } else if (distinctTeamCount == 1 && s.TeamId != firstTeam) {
                distinctTeamCount = 2;
            }
            if (s.IsAlive) {
                if (aliveTeamCount == 0) {
                    aliveTeamId = s.TeamId;
                    aliveTeamFirstSlot = s.SlotId;
                    aliveTeamCount = 1;
                } else if (aliveTeamCount == 1 && s.TeamId != aliveTeamId) {
                    aliveTeamCount = 2;
                }
            }
        }
        if (seatedCount == 0) return;
        SimMatchOutcome decided = default!;
        int winnerSlot = default!;
        if (distinctTeamCount <= 1) {
            if (aliveTeamCount > 0) return;
            decided = SimMatchOutcome.Draw;
            winnerSlot = -1;
        } else {
            if (aliveTeamCount == 0) {
                decided = SimMatchOutcome.Draw;
                winnerSlot = -1;
            }
            else if (aliveTeamCount == 1) {
                decided = new SimMatchOutcome.TeamWin(aliveTeamId);
                winnerSlot = aliveTeamFirstSlot;
            }
            else {
                return;
            }
        }
        if (Phase == SimPhase.Running) {
            TriggerMatchOutcome(decided, winnerSlot, fromDeathReport: true, sink: sink);
        } else if (Phase == SimPhase.PendingResult && _outcomeFromDeathReport && decided == SimMatchOutcome.Draw) {
            PendingOutcome = SimMatchOutcome.Draw;
        }
    }

    private void TriggerMatchOutcome(SimMatchOutcome outcome, int winnerSlotId, bool fromDeathReport, BattleEventSink? sink) {
        if (Phase != SimPhase.Running) return;
        PendingOutcome = outcome;
        _outcomeFromDeathReport = fromDeathReport;
        Phase = SimPhase.PendingResult;
        _resultDispatchAtMs = NowMs + Math.Max(Config.GameOverDelayMs, 0L);
        sink?.OnMatchOutcomePending(outcome, winnerSlotId);
    }

    private void FinalizeMatch(BattleEventSink? sink) {
        if (Phase == SimPhase.Finished) return;
        var finalOutcome = PendingOutcome ?? SimMatchOutcome.Draw;
        Outcome = finalOutcome;
        Phase = SimPhase.Finished;
        sink?.OnMatchFinished(finalOutcome);
    }

    // ========================================================================
    // 零分配内部观测视图实现
    // ========================================================================
    // ========================================================================
    // 零分配内部观测视图实现
    // ========================================================================
    private sealed class SimObservationView : BattleObservationView {
        private readonly BattleSimulation _outer;

        public SimObservationView(BattleSimulation outer) {
            _outer = outer;
            SelfSlotId = 0;
            SelfTeamId = 0;
        }

        public int SelfSlotId { get; set; }

        public int SelfTeamId { get; set; }

        public long NowMs => _outer.NowMs;

        public long ElapsedMs => _outer.ElapsedMs;

        public int MapId => _outer.MapId;

        public int BoardRows => _outer.Height;

        public int BoardCols => _outer.Width;

        public long BombFuseMs => _outer.Config.BombFuseMs;

        public long FlameWindowMs => _outer.Board.FlameWindowMs;

        public long MinBombCooldownMs => _outer.Config.MinBombCooldownMs;

        public long BoxPushHoldMs => _outer.Config.BoxPushHoldMs;

        public TileKind TileKindAt(int row, int col) => _outer.Board.TileKindAt(row, col);

        public int TileHpAt(int row, int col) => _outer.Board.TileHpAt(row, col);

        public bool IsPinTileAt(int row, int col) => _outer.Board.IsPinTileAt(row, col);

        public int BoxSlideRemainingMsAt(int row, int col) => _outer.Board.BoxSlideRemainingMsAt(row, col, _outer.NowMs);

        public bool CanPushMovableBox(int slotId, int boxRow, int boxCol, BotMoveDirection dir) => _outer.CanPushMovableBox(slotId, boxRow, boxCol, dir);

        public bool HasBombAt(int row, int col) => _outer.HasActiveBombAt(row, col);

        public int DangerAt(int row, int col) {
            if (!_outer.Board.InBounds(row, col)) return 0;
            var buf = _outer.EnsureDangerMapComputed();
            return buf[_outer.Board.CellIndex(row, col)];
        }

        public int FlameRemainingMsAt(int row, int col) => _outer.Board.FlameRemainingMsAt(row, col, _outer.NowMs);

        public int ObstacleTypeAt(int row, int col) => _outer.Board.ObstacleTypeAt(row, col);

        public int ItemTypeAt(int row, int col) => _outer.Board.ItemTypeAt(row, col);

        public BattleItemCategory? ItemCategoryAt(int row, int col) => _outer.Board.ItemCategoryAt(row, col);

        public bool SlotHasSeat(int slotId) => _outer.Slots.GetOrNull(slotId)?.HasSeat ?? false;

        public int SlotTeamId(int slotId) => _outer.Slots.GetOrNull(slotId)?.TeamId ?? -1;

        public bool SlotIsAlive(int slotId) => _outer.Slots.GetOrNull(slotId)?.IsAlive ?? false;

        public bool SlotIsTrapped(int slotId) => _outer.Slots.GetOrNull(slotId)?.IsTrapped ?? false;

        public int SlotPosX(int slotId) => _outer.Slots.GetOrNull(slotId)?.PosX ?? 0;

        public int SlotPosY(int slotId) => _outer.Slots.GetOrNull(slotId)?.PosY ?? 0;

        public int SlotGridRow(int slotId) => _outer.Slots.GetOrNull(slotId)?.GridRow ?? 0;

        public int SlotGridCol(int slotId) => _outer.Slots.GetOrNull(slotId)?.GridCol ?? 0;

        public int SlotBombCapacity(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.BombCapacity ?? 1;

        public int SlotMaxBombCapacity(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.MaxBombCapacity ?? 1;

        public int SlotActiveBombs(int slotId) => _outer.ActiveBombCountForSlot(slotId);

        public int SlotBombPower(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.BombPower ?? 1;

        public int SlotMaxBombPower(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.MaxBombPower ?? 1;

        public int SlotSpeedLevel(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.EffectiveSpeedLevel ?? 5;

        public int SlotMaxSpeedLevel(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.MaxSpeedLevel ?? 5;

        public long SlotSpeedPxPerSec(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.SpeedPxPerSec ?? BattleSimulation.DefaultFallbackSpeedPxPerSec;

        public bool SlotIsRiding(int slotId) => _outer.Slots.GetOrNull(slotId)?.IsRiding ?? false;

        public int SlotVehicleItemType(int slotId) => _outer.Slots.GetOrNull(slotId)?.VehicleItemType ?? -1;

        public bool SlotCanPassBox(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.CanPassBox ?? false;

        public bool SlotCannotEatItem(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.CannotEatItem ?? false;

        public bool SlotCanKick(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.CanKick ?? false;

        public bool SlotCanPunch(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.CanPunch ?? false;

        public bool SlotHasShield(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.HasShield ?? false;

        public int SlotNeedleCount(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.NeedleCount ?? 0;

        public int SlotActiveItemType(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.ActiveItemType ?? -1;

        public ActiveItemKind SlotActiveItemKind(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.ActiveItemKind ?? ActiveItemKind.None;

        public int SlotActiveItemCount(int slotId) => _outer.Slots.GetOrNull(slotId)?.Stats?.ActiveItemCount ?? 0;

        public long SlotShieldRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            return Math.Max((s.ShieldUntilMs - _outer.NowMs), 0L);
        }

        public bool SlotIsSpringJumping(int slotId) => _outer.Slots.GetOrNull(slotId)?.IsSpringJumping(_outer.NowMs) ?? false;

        public long SlotSpringJumpRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            if (!s.IsSpringJumping(_outer.NowMs)) return 0L;
            return Math.Max((s.SpringJumpUntilMs - _outer.NowMs), 0L);
        }

        public long SlotDartCooldownRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            return Math.Max((s.LastDartAtMs + _outer.Config.DartCooldownMs - _outer.NowMs), 0L);
        }

        public long SlotInvulnRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            var dismountRem = Math.Max((s.DismountInvulnUntilMs - _outer.NowMs), 0L);
            var shieldRem = Math.Max((s.ShieldUntilMs - _outer.NowMs), 0L);
            return Math.Max(dismountRem, shieldRem);
        }

        public long SlotRideAnimLockRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            return Math.Max((s.RideAnimLockUntilMs - _outer.NowMs), 0L);
        }

        public long SlotTrappedRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            if (!s.IsTrapped || s.TrappedUntilMs <= 0L) return 0L;
            return Math.Max((s.TrappedUntilMs - _outer.NowMs), 0L);
        }

        public long SlotBombCooldownRemainingMs(int slotId) {
            var s = _outer.Slots.GetOrNull(slotId);
            if (s is null) return 0L;
            return Math.Max((s.LastBombAtMs + _outer.Config.MinBombCooldownMs - _outer.NowMs), 0L);
        }

        public BotMoveDirection SlotFacingDir(int slotId) => _outer.Slots.GetOrNull(slotId)?.LastMoveDir ?? BotMoveDirection.Down;

        public int BombCount => _outer.ActiveBombCount;

        public int BombIdAt(int index) => _outer._bombPool[index].Id;

        public int BombOwnerAt(int index) => _outer._bombPool[index].OwnerSlotId;

        public int BombRowAt(int index) => _outer._bombPool[index].GridRow;

        public int BombColAt(int index) => _outer._bombPool[index].GridCol;

        public int BombPowerAt(int index) => _outer._bombPool[index].Power;

        public long BombRemainingMsAt(int index) => Math.Max((_outer._bombPool[index].ExpireAtMs - NowMs), 0L);

        public bool BombIsRemoteAt(int index) => _outer._bombPool[index].IsRemote;

        public bool BombIsMovingAt(int index) => _outer._bombPool[index].IsMoving;

        public long BombLandingFuseMsAt(int index) => _outer._bombPool[index].LandingFuseMs;

        public int GroundItemCount => _outer.Board.ActiveItemCount;

        public int GroundItemSeqAt(int index) => _outer.Board.ActiveItemSeqAt(index);

        public int GroundItemRowAt(int index) => _outer.Board.RowOf(_outer.Board.ActiveItemCellAt(index));

        public int GroundItemColAt(int index) => _outer.Board.ColOf(_outer.Board.ActiveItemCellAt(index));

        public int GroundItemTypeAt(int index) => _outer.Board.ActiveItemTypeAt(index);

        public BattleItemCategory GroundItemCategoryAt(int index) => BattleAttrCatalog.ItemCategory(_outer.Board.ActiveItemTypeAt(index));
    }

    public const int DefaultBombCapacity = 128;

    public const int MaxActiveBombs = 1024;

    public const int MaxPendingDarts = 32;

    public const int SpringActionBase = 31;

    public static readonly long DefaultFallbackSpeedPxPerSec = BattleAttrCatalog.SpeedLevelToPxPerSec(5);

    // 补全未显式指定像素出生点（`spawnPosX < 0 || spawnPosY < 0`）的槽位规格；全部已指定时零分配原样返回。
    public static IReadOnlyList<SimSlotSpec> ResolveSlotSpawns(MapTemplate? template, IReadOnlyList<SimSlotSpec> slotSpecs) {
        var needsResolve = false;
        for (int i = 0, iLimit = slotSpecs.Count; i < iLimit; i++) {
            var spec = slotSpecs[i];
            if (spec.SpawnPosX < 0 || spec.SpawnPosY < 0) {
                needsResolve = true;
                break;
            }
        }
        if (!needsResolve) return slotSpecs;
        return slotSpecs.Select((spec, idx) => ((Func<SimSlotSpec>)(() => {
        if (spec.SpawnPosX >= 0 && spec.SpawnPosY >= 0) {
        return spec;
        } else {
        var (px, py) = template?.SpawnCell(idx)?.ToBomberPixel()
                                ?? SimConfig.DefaultSpawnPixel(spec.SlotId);
        return spec.Copy(spawnPosX: px, spawnPosY: py);
        }
        }))()).ToList();
    }

    // 从地图模板与随机种子直接构造一场纯确定性仿真。
    public static BattleSimulation FromMapTemplate(MapTemplate? template, int mapId, IReadOnlyList<SimSlotSpec> slotSpecs, int randomSeed = 0, SimConfig? config = null, int channelGrade = 0, bool isPracticeMode = false, long startNowMs = 0L) {
        var configResolved = config ?? new SimConfig();
        var w = template?.Width ?? SimConfig.DefaultBoardCols;
        var h = template?.Height ?? SimConfig.DefaultBoardRows;
        return new BattleSimulation(width: w, height: h, mapId: mapId, config: configResolved).Apply(it => it.ResetFromMapTemplate(
                            template: template,
                            slotSpecs: slotSpecs,
                            randomSeed: randomSeed,
                            mapId: mapId,
                            config: configResolved,
                            channelGrade: channelGrade,
                            isPracticeMode: isPracticeMode,
                            startNowMs: startNowMs
                        ));
    }

    // Kotlin 可选参数位于必填参数之前：省略该参数的调用走此重载，默认值与原版一致。
    public static BattleSimulation FromMapTemplate(MapTemplate? template, IReadOnlyList<SimSlotSpec> slotSpecs, int randomSeed = 0, SimConfig? config = null, int channelGrade = 0, bool isPracticeMode = false, long startNowMs = 0L) {
        return FromMapTemplate(template, 0, slotSpecs, randomSeed, config, channelGrade, isPracticeMode, startNowMs);
    }

    //
    // 按真端 `CA.exe sub_45A633 + sub_459C69 + sub_4741C5` 估算发射泡从 `origin` 飞往 `landing`
    // 途中首次触发 `(pinRow, pinCol)` 钉子判定的时间（ms）。
    //
    public static long EstimateClientLaunchedBombPinHitMs(int originRow, int originCol, int landingRow, int landingCol, int pinRow, int pinCol) {
        var cell = SimConfig.CellPx;
        var curX = originCol * cell;
        var curY = originRow * cell + (cell - 1);
        var dstX = landingCol * cell;
        var dstY = landingRow * cell + (cell - 1);
        var ticks = 0;
        while (ticks < 60) {
            ticks++;
            if (curY / cell == pinRow && curX / cell == pinCol) {
                return ticks * SimConfig.ClientTickMs;
            }
            if (curX == dstX && curY == dstY) {
                break;
            }
            var stepX = ClientLaunchStepPx(curX, dstX);
            var stepY = ClientLaunchStepPx(curY, dstY);
            if (dstX < curX) {
                curX -= stepX;
                if (stepX > cell && curX / cell + 1 == pinCol && curY / cell == pinRow) {
                    curX = pinCol * cell;
                }
            } else if (dstX > curX) {
                curX += stepX;
                if (stepX > cell && curX / cell - 1 == pinCol && curY / cell == pinRow) {
                    curX = pinCol * cell;
                }
            } else if (dstY > curY) {
                curY += stepY;
                if (stepY > cell && curY / cell - 1 == pinRow && curX / cell == pinCol) {
                    curY = pinRow * cell;
                }
            } else if (dstY < curY) {
                curY -= stepY;
                if (stepY > cell && curY / cell + 1 == pinRow && curX / cell == pinCol) {
                    curY = pinRow * cell;
                }
            }
        }
        return ticks * SimConfig.ClientTickMs;
    }

    private static int ClientLaunchStepPx(int cur, int dst) {
        var dist = Math.Abs(dst - cur);
        return ((dist > 520 ? 40 : (dist > 152 ? (dist - 1) / 8 + 1 : (dist > 20 ? 20 : dist))));
    }
}
