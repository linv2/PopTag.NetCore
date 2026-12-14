// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/TacticalBotBrain.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// [TacticalBotBrain] 可进化调优的战术参数组（零分配纯值对象，天然适配无头进化搜索与锦标赛调参）。
//
public sealed class TacticalParams {
    public long ReplanIntervalMs { get; }

    // 道具价值按步衰减（每步扣分）。

    public int ItemDecayPerStep { get; }

    // 敌方追击基础分（按空地/穿箱距离递减）。

    public int EnemyChaseBase { get; }

    public int EnemyChaseStepDecay { get; }

    // 敌方逃生咽喉/封口位加分。

    public int InterceptBonus { get; }

    public int ChokepointBonus { get; }

    // 与敌方处于直线水柱射程内的压迫加分。

    public int LinePressureBonus { get; }

    // 前期发育期高效多箱点权重倍率（百分比，100 = 1.0x）。

    public int BoxFarmWeightPct { get; }

    // 放泡：彻底封死敌人（可达格归 0）奖励。

    public int BombKillTrapScore { get; }

    // 放泡：将敌人逃生空间压缩至 <= 2 格奖励（诱导二连泡封杀）。

    public int BombCornerScore { get; }

    // 放泡：每压缩 1 格敌人可达空间的收益。

    public int BombCompressPerCell { get; }

    // 放泡：水柱直接覆盖敌人收益。

    public int BombDirectHitScore { get; }

    // 放泡：触发提前连锁并覆盖敌人的瞬爆收益。

    public int BombChainSurpriseScore { get; }

    // 放泡：每炸毁 1 个新箱子的基础收益。

    public int BombBoxBaseScore { get; }

    // 踩地面陷阱惩罚（非逃生绝境）。

    public int ObstaclePenalty { get; }

    // 延续上一步移动方向的防抖惯性加分。

    public int DirInertiaBonus { get; }

    public TacticalParams(long replanIntervalMs = 60L, int itemDecayPerStep = 280, int enemyChaseBase = 3400, int enemyChaseStepDecay = 240, int interceptBonus = 460, int chokepointBonus = 260, int linePressureBonus = 180, int boxFarmWeightPct = 115, int bombKillTrapScore = 2600, int bombCornerScore = 650, int bombCompressPerCell = 28, int bombDirectHitScore = 140, int bombChainSurpriseScore = 380, int bombBoxBaseScore = 260, int obstaclePenalty = 900, int dirInertiaBonus = 16) {
        ReplanIntervalMs = replanIntervalMs;
        ItemDecayPerStep = itemDecayPerStep;
        EnemyChaseBase = enemyChaseBase;
        EnemyChaseStepDecay = enemyChaseStepDecay;
        InterceptBonus = interceptBonus;
        ChokepointBonus = chokepointBonus;
        LinePressureBonus = linePressureBonus;
        BoxFarmWeightPct = boxFarmWeightPct;
        BombKillTrapScore = bombKillTrapScore;
        BombCornerScore = bombCornerScore;
        BombCompressPerCell = bombCompressPerCell;
        BombDirectHitScore = bombDirectHitScore;
        BombChainSurpriseScore = bombChainSurpriseScore;
        BombBoxBaseScore = bombBoxBaseScore;
        ObstaclePenalty = obstaclePenalty;
        DirInertiaBonus = dirInertiaBonus;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public TacticalParams Copy(long? replanIntervalMs = null, int? itemDecayPerStep = null, int? enemyChaseBase = null, int? enemyChaseStepDecay = null, int? interceptBonus = null, int? chokepointBonus = null, int? linePressureBonus = null, int? boxFarmWeightPct = null, int? bombKillTrapScore = null, int? bombCornerScore = null, int? bombCompressPerCell = null, int? bombDirectHitScore = null, int? bombChainSurpriseScore = null, int? bombBoxBaseScore = null, int? obstaclePenalty = null, int? dirInertiaBonus = null) => new TacticalParams(replanIntervalMs: replanIntervalMs ?? ReplanIntervalMs, itemDecayPerStep: itemDecayPerStep ?? ItemDecayPerStep, enemyChaseBase: enemyChaseBase ?? EnemyChaseBase, enemyChaseStepDecay: enemyChaseStepDecay ?? EnemyChaseStepDecay, interceptBonus: interceptBonus ?? InterceptBonus, chokepointBonus: chokepointBonus ?? ChokepointBonus, linePressureBonus: linePressureBonus ?? LinePressureBonus, boxFarmWeightPct: boxFarmWeightPct ?? BoxFarmWeightPct, bombKillTrapScore: bombKillTrapScore ?? BombKillTrapScore, bombCornerScore: bombCornerScore ?? BombCornerScore, bombCompressPerCell: bombCompressPerCell ?? BombCompressPerCell, bombDirectHitScore: bombDirectHitScore ?? BombDirectHitScore, bombChainSurpriseScore: bombChainSurpriseScore ?? BombChainSurpriseScore, bombBoxBaseScore: bombBoxBaseScore ?? BombBoxBaseScore, obstaclePenalty: obstaclePenalty ?? ObstaclePenalty, dirInertiaBonus: dirInertiaBonus ?? DirInertiaBonus);

    public override bool Equals(object? obj) => obj is TacticalParams other && EqualityComparer<long>.Default.Equals(ReplanIntervalMs, other.ReplanIntervalMs) && EqualityComparer<int>.Default.Equals(ItemDecayPerStep, other.ItemDecayPerStep) && EqualityComparer<int>.Default.Equals(EnemyChaseBase, other.EnemyChaseBase) && EqualityComparer<int>.Default.Equals(EnemyChaseStepDecay, other.EnemyChaseStepDecay) && EqualityComparer<int>.Default.Equals(InterceptBonus, other.InterceptBonus) && EqualityComparer<int>.Default.Equals(ChokepointBonus, other.ChokepointBonus) && EqualityComparer<int>.Default.Equals(LinePressureBonus, other.LinePressureBonus) && EqualityComparer<int>.Default.Equals(BoxFarmWeightPct, other.BoxFarmWeightPct) && EqualityComparer<int>.Default.Equals(BombKillTrapScore, other.BombKillTrapScore) && EqualityComparer<int>.Default.Equals(BombCornerScore, other.BombCornerScore) && EqualityComparer<int>.Default.Equals(BombCompressPerCell, other.BombCompressPerCell) && EqualityComparer<int>.Default.Equals(BombDirectHitScore, other.BombDirectHitScore) && EqualityComparer<int>.Default.Equals(BombChainSurpriseScore, other.BombChainSurpriseScore) && EqualityComparer<int>.Default.Equals(BombBoxBaseScore, other.BombBoxBaseScore) && EqualityComparer<int>.Default.Equals(ObstaclePenalty, other.ObstaclePenalty) && EqualityComparer<int>.Default.Equals(DirInertiaBonus, other.DirInertiaBonus);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(ReplanIntervalMs);
            hash.Add(ItemDecayPerStep);
            hash.Add(EnemyChaseBase);
            hash.Add(EnemyChaseStepDecay);
            hash.Add(InterceptBonus);
            hash.Add(ChokepointBonus);
            hash.Add(LinePressureBonus);
            hash.Add(BoxFarmWeightPct);
            hash.Add(BombKillTrapScore);
            hash.Add(BombCornerScore);
            hash.Add(BombCompressPerCell);
            hash.Add(BombDirectHitScore);
            hash.Add(BombChainSurpriseScore);
            hash.Add(BombBoxBaseScore);
            hash.Add(ObstaclePenalty);
            hash.Add(DirInertiaBonus);
            return hash.ToHashCode();
        }

    public override string ToString() => $"TacticalParams(replanIntervalMs={ReplanIntervalMs}, itemDecayPerStep={ItemDecayPerStep}, enemyChaseBase={EnemyChaseBase}, enemyChaseStepDecay={EnemyChaseStepDecay}, interceptBonus={InterceptBonus}, chokepointBonus={ChokepointBonus}, linePressureBonus={LinePressureBonus}, boxFarmWeightPct={BoxFarmWeightPct}, bombKillTrapScore={BombKillTrapScore}, bombCornerScore={BombCornerScore}, bombCompressPerCell={BombCompressPerCell}, bombDirectHitScore={BombDirectHitScore}, bombChainSurpriseScore={BombChainSurpriseScore}, bombBoxBaseScore={BombBoxBaseScore}, obstaclePenalty={ObstaclePenalty}, dirInertiaBonus={DirInertiaBonus})";
}

public sealed class TacticalBotBrain : BotBrain {
    private readonly TacticalParams _params;

    public TacticalBotBrain(TacticalParams? parameters = null) {
        var parametersResolved = parameters ?? new TacticalParams();
        _params = parametersResolved;
        Id = BrainId;
        _grid = new BotSpaceTimeGrid();
        _simGrid = new BotSpaceTimeGrid();
        _pushPlanner = new BotBoxPushPlanner();
        _activePlanner = new BotActiveItemPlanner();
        _bufCells = 0;
        _itemField = new int[0];
        _avoidOverwriteItem = new bool[0];
        _hasAvoidOverwriteItems = false;
        _preferWireBreakout = false;
        _boxField = new int[0];
        _interceptField = new int[0];
        _distToEnemy = new int[0];
        _walkCost = new int[0];
        _walkVisited = new bool[0];
        _safeDist = new int[0];
        _cellStaticScore = new int[0];
        _bfsQueue = new int[0];
        _bfsInQueue = new bool[0];
        _enemyBfsDist = new int[0];
        _stVisited = new byte[0];
        _stQueue = new int[0];
        _cellReached = new bool[0];
        _candDist = new int[0];
        _candFirstDir = new int[0];
        _candArriveMs = new int[0];
        _topCandCells = new int[TopBombCandidates];
        _topCandPriorities = new int[TopBombCandidates];
        _enemyCells = new int[DomainConstants.MaxSessionSlots];
        _enemyTrapped = new bool[DomainConstants.MaxSessionSlots];
        _enemyTrappedRemMs = new long[DomainConstants.MaxSessionSlots];
        _enemySpeedPx = new long[DomainConstants.MaxSessionSlots];
        _enemyReachBefore = new int[DomainConstants.MaxSessionSlots];
        _enemyCount = 0;
        _allyCells = new int[DomainConstants.MaxSessionSlots];
        _allyTrapped = new bool[DomainConstants.MaxSessionSlots];
        _allyTrappedRemMs = new long[DomainConstants.MaxSessionSlots];
        _allyCount = 0;
        _lastDirIdx = -1;
        _plannedMove = BotMoveDirection.None;
        _lastPlanAtMs = long.MinValue / 4;
        _lastBombCount = -1;
        _lastSelfCell = -1;
        _lastTrappedMask = 0;
        _oscAnchorPosX = int.MinValue;
        _oscAnchorPosY = int.MinValue;
        _oscFlipCount = 0;
        _oscLastFlipAtMs = long.MinValue / 4;
        _oscBlockedCell = -1;
        _oscBlockedDir = -1;
        _oscBlockedUntilMs = 0L;
        _oscBlockedBombCount = -1;
        _stallTrackPosX = int.MinValue;
        _stallTrackPosY = int.MinValue;
        _stallTrackSinceMs = 0L;
        _stallTrackDir = -1;
        _blockedCell = -1;
        _blockedDir = -1;
        _blockedUntilMs = 0L;
        _scFound = false;
        _scBestDir = -1;
        _scFallbackDir = -1;
        _scVisitedCells = 0;
        _scBestScore = int.MinValue;
        _scBestEscapeDirs = 0;
    }

    public string Id { get; }

    private readonly BotSpaceTimeGrid _grid;

    private readonly BotSpaceTimeGrid _simGrid;

    private readonly BotBoxPushPlanner _pushPlanner;

    private readonly BotActiveItemPlanner _activePlanner;

    // 每实例复用数组（零 GC）
    private int _bufCells;

    private int[] _itemField;

    private bool[] _avoidOverwriteItem;

    private bool _hasAvoidOverwriteItems;

    private bool _preferWireBreakout;

    private int[] _boxField;

    private int[] _interceptField;

    private int[] _distToEnemy;

    private int[] _walkCost;

    private bool[] _walkVisited;

    private int[] _safeDist;

    private int[] _cellStaticScore;

    private int[] _bfsQueue;

    private bool[] _bfsInQueue;

    private int[] _enemyBfsDist;

    private byte[] _stVisited;

    private int[] _stQueue;

    private bool[] _cellReached;

    private int[] _candDist;

    private int[] _candFirstDir;

    private int[] _candArriveMs;

    private readonly int[] _topCandCells;

    private readonly int[] _topCandPriorities;

    // 敌友缓存
    private readonly int[] _enemyCells;

    private readonly bool[] _enemyTrapped;

    private readonly long[] _enemyTrappedRemMs;

    private readonly long[] _enemySpeedPx;

    private readonly int[] _enemyReachBefore;

    private int _enemyCount;

    private readonly int[] _allyCells;

    private readonly bool[] _allyTrapped;

    private readonly long[] _allyTrappedRemMs;

    private int _allyCount;

    // 决策节流与防卡死状态
    private int _lastDirIdx;

    private BotMoveDirection _plannedMove;

    private long _lastPlanAtMs;

    private int _lastBombCount;

    private int _lastSelfCell;

    private int _lastTrappedMask;

    // 减少原地抽搐
    private int _oscAnchorPosX;

    private int _oscAnchorPosY;

    private int _oscFlipCount;

    private long _oscLastFlipAtMs;

    private int _oscBlockedCell;

    private int _oscBlockedDir;

    private long _oscBlockedUntilMs;

    private int _oscBlockedBombCount;

    private int _stallTrackPosX;

    private int _stallTrackPosY;

    private long _stallTrackSinceMs;

    private int _stallTrackDir;

    private int _blockedCell;

    private int _blockedDir;

    private long _blockedUntilMs;

    // ScoreCells 输出槽
    private bool _scFound;

    private int _scBestDir;

    private int _scFallbackDir;

    private int _scVisitedCells;

    private int _scBestScore;

    private int _scBestEscapeDirs;

    public void Reset() {
        _lastDirIdx = -1;
        _plannedMove = BotMoveDirection.None;
        _lastPlanAtMs = long.MinValue / 4;
        _lastBombCount = -1;
        _lastSelfCell = -1;
        _lastTrappedMask = 0;
        _oscAnchorPosX = int.MinValue;
        _oscAnchorPosY = int.MinValue;
        _oscFlipCount = 0;
        _oscLastFlipAtMs = long.MinValue / 4;
        _oscBlockedCell = -1;
        _oscBlockedDir = -1;
        _oscBlockedUntilMs = 0L;
        _oscBlockedBombCount = -1;
        _stallTrackPosX = int.MinValue;
        _stallTrackPosY = int.MinValue;
        _stallTrackSinceMs = 0L;
        _stallTrackDir = -1;
        _blockedCell = -1;
        _blockedDir = -1;
        _blockedUntilMs = 0L;
        _pushPlanner.Reset();
        _activePlanner.Reset();
    }

    public BotRoomIntent DecideRoom(BotRoomObservation obs) => (!obs.SelfReady ? new BotRoomIntent(ready: true) : new BotRoomIntent());

    public BotBattleIntent DecideBattle(BattleObservationView obs) {
        if (!obs.SelfHasSeat || !obs.SelfIsAlive) {
            _plannedMove = BotMoveDirection.None;
            return _idleIntent;
        }
        if (obs.SelfIsTrapped) {
            _plannedMove = BotMoveDirection.None;
            if (_activePlanner.ShouldUseNeedle(obs)) {
                _lastPlanAtMs = long.MinValue / 4;
                return _useItemNoMoveIntent;
            }
            return _idleIntent;
        }
        if (obs.SelfIsSpringJumping) {
            _plannedMove = BotMoveDirection.None;
            return _idleIntent;
        }
        var rows = obs.BoardRows;
        var cols = obs.BoardCols;
        var cellCount = rows * cols;
        if (cellCount <= 0) return _idleIntent;
        EnsureBuffers(cellCount);
        var selfRow = obs.SelfGridRow;
        var selfCol = obs.SelfGridCol;
        if (!obs.InBounds(selfRow, selfCol)) return _idleIntent;
        var selfCell = selfRow * cols + selfCol;
        var nowMs = obs.NowMs;
        UpdateStallDetector(obs, selfCell, nowMs);
        // 检查是否有受困状态突变或突发危险
        var trappedMask = 0;
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (obs.SlotHasSeat(s) && obs.SlotIsAlive(s) && obs.SlotIsTrapped(s)) {
                trappedMask = trappedMask | (1 << s);
            }
        }
        var selfDangerHint = obs.DangerAt(selfRow, selfCol);
        bool frontDangerImminent;
        if (_plannedMove != BotMoveDirection.None) {
            var fr = selfRow + _plannedMove.Dy;
            var fc = selfCol + _plannedMove.Dx;
            frontDangerImminent = obs.InBounds(fr, fc) && (obs.DangerAt(fr, fc) >= 0 && obs.DangerAt(fr, fc) <= 900);
        } else {
            frontDangerImminent = false;
        }
        var needReplan = nowMs - _lastPlanAtMs >= _params.ReplanIntervalMs ||
                    selfCell != _lastSelfCell ||
                    obs.BombCount != _lastBombCount ||
                    trappedMask != _lastTrappedMask ||
                    (selfDangerHint >= 0 && selfDangerHint <= 900)||
                    frontDangerImminent;
        if (!needReplan) {
            return CachedIntent(_plannedMove, placeBomb: false);
        }
        if (!_grid.Build(obs)) {
            return _idleIntent;
        }
        _lastPlanAtMs = nowMs;
        _lastSelfCell = selfCell;
        _lastBombCount = obs.BombCount;
        _lastTrappedMask = trappedMask;
        // 1) 收集实体与发育阶段指标
        CollectEntities(obs, cols);
        var canPassBox = obs.SelfCanPassBox;
        var farmNeed = ComputeFarmNeed(obs); // 0.0 (满配猎杀) ~ 1.0 (开局急需发育)
        var stepMs = BotSpaceTimeGrid.StepTimeMs(obs.SelfSpeedPxPerSec);
        var selfPosX = obs.SelfPosX;
        var selfPosY = obs.SelfPosY;
        var selfSpeedPx = obs.SelfSpeedPxPerSec;
        var invulnBuckets = Math.Clamp(((int)(obs.SelfInvulnRemainingMs) / BotSpaceTimeGrid.BucketMs), 0, 15);
        var selfDangerNow = _grid.IsUnsafeEver(selfCell);
        var blockMask = (nowMs < _blockedUntilMs && _blockedCell == selfCell && (_blockedDir >= 0 && _blockedDir <= 3) ? 1 << _blockedDir : 0);
        if (!selfDangerNow && nowMs < _oscBlockedUntilMs && _oscBlockedCell == selfCell &&
                    (_oscBlockedDir >= 0 && _oscBlockedDir <= 3)&& obs.BombCount == _oscBlockedBombCount) {
            blockMask = blockMask | (1 << _oscBlockedDir);
        }
        // 2) 构建各类战术势场（先算敌方距离与穿箱 WalkCost，以便识别铁丝网隔断并提升弹簧鞋拾取权重与单口袋保护）
        ComputeEnemyDistBfs(cols, cellCount);
        ComputeWalkCostDijkstra(_grid, cols, cellCount, allowBarbedWire: false);
        var separatedByBarrier = _enemyCount > 0 && _walkCost[selfCell] >= InfWalkCost;
        var allowWireWalk = separatedByBarrier && obs.SelfActiveItemKind == ActiveItemKind.Spring && obs.SelfActiveItemCount > 0;
        _preferWireBreakout = allowWireWalk;
        if (allowWireWalk) {
            ComputeWalkCostDijkstra(_grid, cols, cellCount, allowBarbedWire: true);
        }
        BuildMarginalItemField(obs, cols, cellCount, stepMs, separatedByBarrier);
        ComputeSafeDistBfs(_grid, cols, cellCount, canPassBox);
        BuildBoxYieldField(obs, cols, cellCount, farmNeed, stepMs, canPassBox);
        BuildEnemyInterceptField(cols, cellCount);
        // 3) 基准时空评分决策
        var canPlaceBomb = obs.SelfCanPlaceBombNow;
        var baseFound = RunScoreCells(
                    g: _grid,
                    startCell: selfCell,
                    stepMs: stepMs,
                    startPosX: selfPosX,
                    startPosY: selfPosY,
                    speedPx: selfSpeedPx,
                    minBucket: 0,
                    maxBucket: MaxSearchBucket,
                    requireEscapeAtEnd: false,
                    scoringMode: true,
                    inDangerMode: selfDangerNow,
                    invulnBuckets: invulnBuckets,
                    canPassBox: canPassBox,
                    avoidObstacles: !selfDangerNow,
                    canPlaceBombFlag: canPlaceBomb,
                    bombPower: obs.SelfBombPower,
                    farmNeed: farmNeed,
                    prevDirIdx: _lastDirIdx,
                    startBlockedMask: blockMask,
                    avoidOverwrite: _hasAvoidOverwriteItems
                );
        if (!baseFound && _hasAvoidOverwriteItems) {
            baseFound = RunScoreCells(
                            g: _grid,
                            startCell: selfCell,
                            stepMs: stepMs,
                            startPosX: selfPosX,
                            startPosY: selfPosY,
                            speedPx: selfSpeedPx,
                            minBucket: 0,
                            maxBucket: MaxSearchBucket,
                            requireEscapeAtEnd: false,
                            scoringMode: true,
                            inDangerMode: selfDangerNow,
                            invulnBuckets: invulnBuckets,
                            canPassBox: canPassBox,
                            avoidObstacles: !selfDangerNow,
                            canPlaceBombFlag: canPlaceBomb,
                            bombPower: obs.SelfBombPower,
                            farmNeed: farmNeed,
                            prevDirIdx: _lastDirIdx,
                            startBlockedMask: blockMask,
                            avoidOverwrite: false
                        );
        }
        var chosenDir = (baseFound ? _scBestDir : _scFallbackDir);
        var shouldUseActiveItem = false;
        var activeItemDirIdx = -1;
        if (!baseFound && selfDangerNow) {
            var immediateSafeEmerg = PickEmergencyEscapeDir(
                            g: _grid,
                            selfCell: selfCell,
                            selfPosX: selfPosX,
                            selfPosY: selfPosY,
                            selfSpeedPx: selfSpeedPx,
                            canPassBox: canPassBox,
                            blockMask: blockMask,
                            onlyImmediateSafe: true
                        );
            if ((immediateSafeEmerg >= 0 && immediateSafeEmerg <= 3)) {
                chosenDir = immediateSafeEmerg;
            } else {
                var springEscapeDir = _activePlanner.PlanEmergencySpringDir(
                                    obs: obs,
                                    grid: _grid,
                                    selfCell: selfCell,
                                    invulnBuckets: invulnBuckets
                                );
                if ((springEscapeDir >= 0 && springEscapeDir <= 3)) {
                    shouldUseActiveItem = true;
                    activeItemDirIdx = springEscapeDir;
                    chosenDir = -1;
                } else {
                    var pushEscape = _pushPlanner.PlanEmergencyPushDir(
                                            obs: obs,
                                            grid: _grid,
                                            simGrid: _simGrid,
                                            selfCell: selfCell,
                                            selfPosX: selfPosX,
                                            selfPosY: selfPosY,
                                            selfSpeedPx: selfSpeedPx,
                                            stepMs: stepMs,
                                            invulnBuckets: invulnBuckets,
                                            blockMask: blockMask
                                        );
                    if ((pushEscape >= 0 && pushEscape <= 3)) {
                        chosenDir = pushEscape;
                    } else if (chosenDir < 0) {
                        var emerg = PickEmergencyEscapeDir(
                                                    g: _grid,
                                                    selfCell: selfCell,
                                                    selfPosX: selfPosX,
                                                    selfPosY: selfPosY,
                                                    selfSpeedPx: selfSpeedPx,
                                                    canPassBox: canPassBox,
                                                    blockMask: blockMask,
                                                    onlyImmediateSafe: false
                                                );
                        if ((emerg >= 0 && emerg <= 3)) {
                            chosenDir = emerg;
                        }
                    }
                }
            }
        }
        // 绝境/脚下即爆护盾保命
        if (!shouldUseActiveItem && _activePlanner.ShouldActivateShield(
                        obs: obs,
                        grid: _grid,
                        selfCell: selfCell,
                        selfDangerNow: selfDangerNow,
                        baseFound: baseFound,
                        chosenDir: chosenDir,
                        selfPosX: selfPosX,
                        selfPosY: selfPosY,
                        selfSpeedPx: selfSpeedPx
                    )) {
            shouldUseActiveItem = true;
            activeItemDirIdx = -1;
        }
        var shouldPlaceBomb = false;
        // 4) 紧急受困交互：优先安全救队友；其次在安全时冲刺补刀受困敌人（只要当前未着火且能安全绕行即可触发）
        var urgentAction = false;
        if (baseFound && obs.FlameRemainingMsAt(selfRow, selfCol) == 0) {
            var rescueDir = SearchUrgentTrappedTarget(
                            g: _grid,
                            startCell: selfCell,
                            stepMs: stepMs,
                            startPosX: selfPosX,
                            startPosY: selfPosY,
                            speedPx: selfSpeedPx,
                            canPassBox: canPassBox,
                            invulnBuckets: invulnBuckets,
                            startBlockedMask: blockMask,
                            targetAllies: true
                        );
            if (rescueDir >= -1) {
                chosenDir = rescueDir;
                urgentAction = true;
            } else {
                var finishDir = SearchUrgentTrappedTarget(
                                    g: _grid,
                                    startCell: selfCell,
                                    stepMs: stepMs,
                                    startPosX: selfPosX,
                                    startPosY: selfPosY,
                                    speedPx: selfSpeedPx,
                                    canPassBox: canPassBox,
                                    invulnBuckets: invulnBuckets,
                                    startBlockedMask: blockMask,
                                    targetAllies: false
                                );
                if (finishDir >= -1) {
                    chosenDir = finishDir;
                    urgentAction = true;
                }
            }
        }
        // 5) 放泡反事实前瞻（只在安全格放泡保证零送头；融合 1.8s 战术压迫窗 + 双泡连环封杀前瞻）
        var walkCostBefore = _walkCost[selfCell];
        if (!urgentAction && !selfDangerNow && canPlaceBomb && _grid.BombAtCell[selfCell] < 0) {
            var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 150), 350);
            var fullHorizonBucket = Math.Min(((fuseMs + (int)(obs.FlameWindowMs) + 99) / BotSpaceTimeGrid.BucketMs + 1), MaxSearchBucket);
            // 使用 1.8s 战术封锁视界衡量即时逃生压迫（3.4s 视界太长，敌人几乎总能跑出整张图）
            var tacticalHorizonBucket = Math.Min(fullHorizonBucket, 18);
            // 计算放泡前各敌人的逃生可达格数
            for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                if (!_enemyTrapped[i]) {
                    var eStep = BotSpaceTimeGrid.StepTimeMs(_enemySpeedPx[i]);
                    RunScoreCells(
                                            g: _grid,
                                            startCell: _enemyCells[i],
                                            stepMs: eStep,
                                            startPosX: -1,
                                            startPosY: -1,
                                            speedPx: _enemySpeedPx[i],
                                            minBucket: tacticalHorizonBucket,
                                            maxBucket: tacticalHorizonBucket,
                                            requireEscapeAtEnd: false,
                                            scoringMode: false,
                                            inDangerMode: false,
                                            invulnBuckets: 0,
                                            canPassBox: false,
                                            avoidObstacles: false,
                                            canPlaceBombFlag: false,
                                            bombPower: 1,
                                            farmNeed: 0f,
                                            prevDirIdx: -1,
                                            startBlockedMask: 0
                                        );
                    _enemyReachBefore[i] = _scVisitedCells;
                } else {
                    _enemyReachBefore[i] = 0;
                }
            }
            var simOk = _simGrid.Build(
                            obs: obs,
                            extraCell1: selfCell,
                            extraPower1: obs.SelfBombPower,
                            extraFuseMs1: fuseMs,
                            extraOwner1: obs.SelfSlotId
                        );
            if (simOk) {
                var newBombIdx = _simGrid.BombCount - 1;
                ComputeSafeDistBfs(_simGrid, cols, cellCount, canPassBox);
                // 5a) 严格护队友及关键地面弹簧鞋检查（被铁丝网隔离且未持弹簧鞋时绝不炸毁地面弹簧鞋）
                var hurtsAlly = WouldBurnCriticalGroundItem(obs, _simGrid, cols, newBombIdx, separatedByBarrier);
                if (!hurtsAlly) {
                    for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
                        var aCell = _allyCells[i];
                        if (!IsAffectedByNewBomb(_grid, _simGrid, aCell, newBombIdx)) continue;
                        if (_allyTrapped[i]) {
                            hurtsAlly = true;
                            break;
                        }
                        var allyOk = RunScoreCells(
                                                g: _simGrid,
                                                startCell: aCell,
                                                stepMs: Math.Max(stepMs, 300),
                                                startPosX: -1,
                                                startPosY: -1,
                                                speedPx: _defaultAllySpeedPxPerSec,
                                                minBucket: fullHorizonBucket,
                                                maxBucket: MaxSearchBucket,
                                                requireEscapeAtEnd: true,
                                                scoringMode: false,
                                                inDangerMode: true,
                                                invulnBuckets: 0,
                                                canPassBox: false,
                                                avoidObstacles: false,
                                                canPlaceBombFlag: false,
                                                bombPower: 1,
                                                farmNeed: 0f,
                                                prevDirIdx: -1,
                                                startBlockedMask: 0
                                            );
                        if (!allyOk) {
                            hurtsAlly = true;
                            break;
                        }
                    }
                }
                // 5b) 自身逃生验证（要求逃生终点至少有安全出路）
                if (!hurtsAlly) {
                    var selfCanEscape = RunScoreCells(
                                            g: _simGrid,
                                            startCell: selfCell,
                                            stepMs: stepMs,
                                            startPosX: selfPosX,
                                            startPosY: selfPosY,
                                            speedPx: selfSpeedPx,
                                            minBucket: 0,
                                            maxBucket: MaxSearchBucket,
                                            requireEscapeAtEnd: true,
                                            scoringMode: true,
                                            inDangerMode: true,
                                            invulnBuckets: invulnBuckets,
                                            canPassBox: canPassBox,
                                            avoidObstacles: false,
                                            canPlaceBombFlag: false,
                                            bombPower: obs.SelfBombPower,
                                            farmNeed: farmNeed,
                                            prevDirIdx: _lastDirIdx,
                                            startBlockedMask: blockMask,
                                            avoidOverwrite: _hasAvoidOverwriteItems
                                        );
                    if (selfCanEscape) {
                        var escapeDir = _scBestDir;
                        var escapeFreedom = _scBestEscapeDirs;
                        // 统计新炸毁箱数与多耐久箱受击数
                        var newBoxesDestroyed = 0;
                        var chippedBoxes = 0;
                        for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
                            if (_simGrid.Terrain[c] == BotSpaceTimeGrid.TerrainBox) {
                                if (_simGrid.BoxDestroyMs[c] < _grid.BoxDestroyMs[c]) {
                                    newBoxesDestroyed++;
                                } else if (_simGrid.SimBoxHp[c] < _grid.SimBoxHp[c]) {
                                    chippedBoxes++;
                                }
                            }
                        }
                        // 统计敌方空间压缩、封死、直击与连锁突袭
                        var killTraps = 0;
                        var cornerTraps = 0;
                        var compressCells = 0;
                        var directHits = 0;
                        var chainSurprises = 0;
                        var minEnemyAfter = int.MaxValue;
                        var closestEnemyIdx = -1;
                        for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                            if (_enemyTrapped[i]) continue;
                            var eCell = _enemyCells[i];
                            var eStep = BotSpaceTimeGrid.StepTimeMs(_enemySpeedPx[i]);
                            RunScoreCells(
                                                            g: _simGrid,
                                                            startCell: eCell,
                                                            stepMs: eStep,
                                                            startPosX: -1,
                                                            startPosY: -1,
                                                            speedPx: _enemySpeedPx[i],
                                                            minBucket: tacticalHorizonBucket,
                                                            maxBucket: tacticalHorizonBucket,
                                                            requireEscapeAtEnd: false,
                                                            scoringMode: false,
                                                            inDangerMode: false,
                                                            invulnBuckets: 0,
                                                            canPassBox: false,
                                                            avoidObstacles: false,
                                                            canPlaceBombFlag: false,
                                                            bombPower: 1,
                                                            farmNeed: 0f,
                                                            prevDirIdx: -1,
                                                            startBlockedMask: 0
                                                        );
                            var after = _scVisitedCells;
                            if (after < minEnemyAfter) {
                                minEnemyAfter = after;
                                closestEnemyIdx = i;
                            }
                            var before = _enemyReachBefore[i];
                            var delta = Math.Max((before - after), 0);
                            compressCells += delta;
                            if (before > 0 && after == 0) {
                                killTraps++;
                            } else if (delta > 0 && after <= 3) {
                                cornerTraps++;
                            }
                            if (_simGrid.IsCellHitByBomb(eCell, newBombIdx)) {
                                directHits++;
                            }
                            if (HasAcceleratedChainHit(_grid, _simGrid, eCell)) {
                                chainSurprises++;
                            }
                        }
                        // 5c) 双泡连环封杀前瞻：手握 >=2 颗空余泡且单泡已将敌人压窄至 <= 8 格时，
                        //     检查逃生方向下一格补第 2 颗泡能否彻底锁死敌人
                        var spareBombsAfter = obs.SelfBombCapacity - obs.SelfActiveBombs - 1;
                        var doubleTrapBonus = 0;
                        if (spareBombsAfter >= 1 &&
                                                    killTraps == 0 &&
                                                    closestEnemyIdx >= 0 &&
                                                    (minEnemyAfter >= 1 && minEnemyAfter <= 8)&&
                                                    (escapeDir >= 0 && escapeDir <= 3)&&
                                                    _allyCount == 0) {
                            var nr = selfRow + BotSpaceTimeGrid.DirDr[escapeDir];
                            var nc = selfCol + BotSpaceTimeGrid.DirDc[escapeDir];
                            if ((nr >= 0 && nr < rows)&& (nc >= 0 && nc < cols)) {
                                var followCell = nr * cols + nc;
                                var followOk = _simGrid.Build(
                                                                    obs: obs,
                                                                    extraCell1: selfCell,
                                                                    extraPower1: obs.SelfBombPower,
                                                                    extraFuseMs1: fuseMs,
                                                                    extraOwner1: obs.SelfSlotId,
                                                                    extraCell2: followCell,
                                                                    extraPower2: obs.SelfBombPower,
                                                                    extraFuseMs2: fuseMs + stepMs,
                                                                    extraOwner2: obs.SelfSlotId
                                                                );
                                if (followOk) {
                                    var eCell = _enemyCells[closestEnemyIdx];
                                    var eStep = BotSpaceTimeGrid.StepTimeMs(_enemySpeedPx[closestEnemyIdx]);
                                    RunScoreCells(
                                                                            g: _simGrid,
                                                                            startCell: eCell,
                                                                            stepMs: eStep,
                                                                            startPosX: -1,
                                                                            startPosY: -1,
                                                                            speedPx: _enemySpeedPx[closestEnemyIdx],
                                                                            minBucket: tacticalHorizonBucket,
                                                                            maxBucket: tacticalHorizonBucket,
                                                                            requireEscapeAtEnd: false,
                                                                            scoringMode: false,
                                                                            inDangerMode: false,
                                                                            invulnBuckets: 0,
                                                                            canPassBox: false,
                                                                            avoidObstacles: false,
                                                                            canPlaceBombFlag: false,
                                                                            bombPower: 1,
                                                                            farmNeed: 0f,
                                                                            prevDirIdx: -1,
                                                                            startBlockedMask: 0
                                                                        );
                                    var afterTwo = _scVisitedCells;
                                    if (afterTwo == 0) {
                                        doubleTrapBonus = 950;
                                    } else if (afterTwo < minEnemyAfter && afterTwo <= 2) {
                                        doubleTrapBonus = 420;
                                    }
                                }
                            }
                        }
                        // 计算放泡后是否显著拉近通往敌人的 WalkCost
                        var walkCostSaved = 0;
                        if (newBoxesDestroyed > 0 && walkCostBefore < InfWalkCost) {
                            ComputeWalkCostDijkstra(
                                                            _simGrid,
                                                            cols,
                                                            cellCount,
                                                            allowBarbedWire: separatedByBarrier && obs.SelfActiveItemKind == ActiveItemKind.Spring
                                                        );
                            walkCostSaved = Math.Max((walkCostBefore - _walkCost[selfCell]), 0);
                        }
                        var combatValue = killTraps * _params.BombKillTrapScore +
                                                    cornerTraps * _params.BombCornerScore +
                                                    compressCells * _params.BombCompressPerCell +
                                                    directHits * _params.BombDirectHitScore +
                                                    chainSurprises * _params.BombChainSurpriseScore +
                                                    doubleTrapBonus;
                        var enemyNearby = _distToEnemy[selfCell] <= 5;
                        // 若敌人就在身边且满配后只剩最后 1 颗泡，不要为了纯炸箱把最后一颗战斗泡用掉
                        var boxProgressHalfUnits = newBoxesDestroyed * 2 + chippedBoxes;
                        var effectiveBoxHalfUnits = (combatValue == 0 && enemyNearby && farmNeed < 0.25f && spareBombsAfter <= 0 && walkCostSaved == 0 ? 0 : (combatValue == 0 && _distToEnemy[selfCell] < InfDist && walkCostSaved == 0 && farmNeed < 0.15f ? 0 : boxProgressHalfUnits));
                        var boxValue = (int)(((effectiveBoxHalfUnits * _params.BombBoxBaseScore * (0.65f + 0.75f * farmNeed)) / 2f)) +
                                                    walkCostSaved * 90;
                        var totalBombScore = combatValue + boxValue;
                        // 仅在近敌存在堵口风险且逃生终点只有 1 条出路时提高门槛；封路/无敌威胁期允许单箱开荒
                        var minThreshold = (escapeFreedom <= 1 && _distToEnemy[selfCell] <= LocalThreatDist ? 420 : 120);
                        if (totalBombScore >= minThreshold) {
                            shouldPlaceBomb = true;
                            chosenDir = escapeDir;
                        }
                    }
                }
            }
        }
        // 5.5) 移动-再放泡规划（Move-Then-Bomb）：破解“交叉口脚下放泡必死、合法放泡格在 1..6 步外”的互锁
        var sealedNeedBreakout = _distToEnemy[selfCell] == InfDist &&
                    obs.SelfActiveBombs == 0 &&
                    _itemField[selfCell] == 0;
        var allowBoxBreakout = _distToEnemy[selfCell] == InfDist || farmNeed >= 0.15f;
        if (!urgentAction && !selfDangerNow && canPlaceBomb && !shouldPlaceBomb && allowBoxBreakout &&
                    (chosenDir < 0 || sealedNeedBreakout)) {
            var moveToBombDir = PlanMoveToBombSite(
                            obs: obs,
                            selfCell: selfCell,
                            stepMs: stepMs,
                            selfPosX: selfPosX,
                            selfPosY: selfPosY,
                            selfSpeedPx: selfSpeedPx,
                            canPassBox: canPassBox,
                            invulnBuckets: invulnBuckets,
                            farmNeed: farmNeed,
                            blockMask: blockMask,
                            walkCostBefore: walkCostBefore,
                            allowBarbedWire: allowWireWalk,
                            separatedByBarrier: separatedByBarrier
                        );
            if ((moveToBombDir >= 0 && moveToBombDir <= 3)) {
                chosenDir = moveToBombDir;
            }
        }
        // 5.6) 主动推可移动箱子规划（仅在真正锁闭困局、受困目标破壁或无路兜底时触发，避免干扰正常战术走位）
        var pushingBox = false;
        var hasOpenPathToEnemy = _distToEnemy[selfCell] < InfDist;
        if (!urgentAction && !selfDangerNow && !shouldPlaceBomb && !canPassBox && _grid.MovableBoxCount > 0) {
            var hasTrappedTarget = false;
            for (int a = 0, aLimit = _allyCount; a < aLimit; a++) {
                if (_allyTrapped[a]) {
                    hasTrappedTarget = true;
                    break;
                }
            }
            if (!hasTrappedTarget) {
                for (int e = 0, eLimit = _enemyCount; e < eLimit; e++) {
                    if (_enemyTrapped[e]) {
                        hasTrappedTarget = true;
                        break;
                    }
                }
            }
            if (chosenDir < 0 || !hasOpenPathToEnemy || hasTrappedTarget) {
                var pushFound = _pushPlanner.PlanPushBox(
                                    obs: obs,
                                    grid: _grid,
                                    simGrid: _simGrid,
                                    selfCell: selfCell,
                                    selfPosX: selfPosX,
                                    selfPosY: selfPosY,
                                    selfSpeedPx: selfSpeedPx,
                                    stepMs: stepMs,
                                    blockMask: blockMask,
                                    hasOpenPathToEnemy: hasOpenPathToEnemy,
                                    enemyCells: _enemyCells,
                                    enemyTrapped: _enemyTrapped,
                                    enemyCount: _enemyCount,
                                    allyCells: _allyCells,
                                    allyTrapped: _allyTrapped,
                                    allyCount: _allyCount,
                                    walkCostBefore: walkCostBefore,
                                    hasChosenMove: chosenDir >= 0
                                );
                if (pushFound) {
                    chosenDir = _pushPlanner.OutFirstDir;
                    pushingBox = _pushPlanner.OutIsMustBreakout || _pushPlanner.OutIsImmediatePush;
                }
            }
        }
        // 5.7) 主动道具进攻与跨障规划（飞镖狙爆 + 弹簧鞋跨越 Camp 铁丝网/隔离障）
        var strategicSpringMove = false;
        if (!selfDangerNow && !shouldUseActiveItem) {
            // 5.7a) 飞镖远程狙爆：不伤己不坑友且能提前瞬爆命中敌人时果断发射
            if (obs.SelfCanUseDartNow && obs.BombCount > 0) {
                var dartDir = _activePlanner.PlanDartShotDir(
                                    obs: obs,
                                    grid: _grid,
                                    simGrid: _simGrid,
                                    selfCell: selfCell,
                                    invulnBuckets: invulnBuckets,
                                    enemyCells: _enemyCells,
                                    enemyTrapped: _enemyTrapped,
                                    enemyCount: _enemyCount,
                                    allyCells: _allyCells,
                                    allyTrapped: _allyTrapped,
                                    allyCount: _allyCount
                                );
                if ((dartDir >= 0 && dartDir <= 3)) {
                    shouldUseActiveItem = true;
                    activeItemDirIdx = dartDir;
                }
            }
            // 5.7b) 弹簧鞋战略跨网/越障：被铁丝网或封锁隔离时优先寻路起跳跨入敌方半场或直达受困目标
            //       若已被铁丝网隔离且存在现成跨网起跳点，优先直奔起跳点跨越（抢占纯炸箱发育泡），避免滞留半场反复刷箱
            if (!shouldUseActiveItem && !urgentAction && (!shouldPlaceBomb || separatedByBarrier) &&
                            obs.SelfActiveItemKind == ActiveItemKind.Spring && obs.SelfActiveItemCount > 0) {
                var springFound = _activePlanner.PlanStrategicSpringCrossing(
                                    obs: obs,
                                    grid: _grid,
                                    selfCell: selfCell,
                                    selfPosX: selfPosX,
                                    selfPosY: selfPosY,
                                    selfSpeedPx: selfSpeedPx,
                                    stepMs: stepMs,
                                    blockMask: blockMask,
                                    enemyCells: _enemyCells,
                                    enemyTrapped: _enemyTrapped,
                                    enemyCount: _enemyCount,
                                    allyCells: _allyCells,
                                    allyTrapped: _allyTrapped,
                                    allyCount: _allyCount,
                                    avoidCells: (_hasAvoidOverwriteItems ? _avoidOverwriteItem : null)
                                );
                if (springFound) {
                    if (_activePlanner.OutImmediateSpring) {
                        shouldPlaceBomb = false;
                        shouldUseActiveItem = true;
                        activeItemDirIdx = _activePlanner.OutDir;
                        chosenDir = -1;
                    } else if (separatedByBarrier || (!shouldPlaceBomb && _activePlanner.OutScore >= 3_500)) {
                        shouldPlaceBomb = false;
                        chosenDir = _activePlanner.OutDir;
                        strategicSpringMove = true;
                    }
                }
            }
        }
        if (!urgentAction && !pushingBox && !strategicSpringMove && !shouldUseActiveItem && !selfDangerNow && !shouldPlaceBomb && (chosenDir >= 0 && chosenDir <= 3)&&
                    (_lastDirIdx >= 0 && _lastDirIdx <= 3)&& chosenDir == BotSpaceTimeGrid.OppositeDirIndex(_lastDirIdx)) {
            var anchorDist = (_oscAnchorPosX == int.MinValue ? int.MaxValue : Math.Abs(selfPosX - _oscAnchorPosX) + Math.Abs(selfPosY - _oscAnchorPosY));
            if (anchorDist <= OscAnchorRadiusPx && nowMs - _oscLastFlipAtMs <= OscFlipWindowMs) {
                _oscFlipCount++;
            } else {
                _oscFlipCount = 1;
                _oscAnchorPosX = selfPosX;
                _oscAnchorPosY = selfPosY;
            }
            _oscLastFlipAtMs = nowMs;
            if (_oscFlipCount >= 2) {
                _oscBlockedCell = selfCell;
                _oscBlockedDir = chosenDir;
                _oscBlockedUntilMs = nowMs + OscBlockMs;
                _oscBlockedBombCount = obs.BombCount;
                chosenDir = -1;
                _lastDirIdx = -1;
                _oscFlipCount = 0;
                _lastPlanAtMs = nowMs - _params.ReplanIntervalMs;
            }
        } else if ((chosenDir >= 0 && chosenDir <= 3)&& _oscAnchorPosX != int.MinValue &&
                    Math.Abs(selfPosX - _oscAnchorPosX) + Math.Abs(selfPosY - _oscAnchorPosY) >= OscClearDistPx) {
            _oscFlipCount = 0;
        }
        if ((chosenDir >= 0 && chosenDir <= 3)) {
            _lastDirIdx = chosenDir;
            _plannedMove = BotSpaceTimeGrid.DirEnums[chosenDir];
        } else {
            _plannedMove = BotMoveDirection.None;
        }
        if (shouldUseActiveItem) {
            _lastPlanAtMs = long.MinValue / 4;
            var itemDir = ((activeItemDirIdx >= 0 && activeItemDirIdx <= 3) ? BotSpaceTimeGrid.DirEnums[activeItemDirIdx] : BotMoveDirection.None);
            return CachedActiveIntent(_plannedMove, shouldPlaceBomb, itemDir);
        }
        return CachedIntent(_plannedMove, shouldPlaceBomb);
    }

    private void EnsureBuffers(int cellCount) {
        if (_bufCells >= cellCount) return;
        _bufCells = cellCount;
        _itemField = new int[cellCount];
        _avoidOverwriteItem = new bool[cellCount];
        _boxField = new int[cellCount];
        _interceptField = new int[cellCount];
        _distToEnemy = new int[cellCount];
        _walkCost = new int[cellCount];
        _walkVisited = new bool[cellCount];
        _safeDist = new int[cellCount];
        _cellStaticScore = new int[cellCount];
        _bfsQueue = new int[cellCount];
        _bfsInQueue = new bool[cellCount];
        _enemyBfsDist = new int[cellCount];
        _cellReached = new bool[cellCount];
        _candDist = new int[cellCount];
        _candFirstDir = new int[cellCount];
        _candArriveMs = new int[cellCount];
        var stSize = cellCount * (MaxSearchBucket + 1);
        _stVisited = new byte[stSize];
        _stQueue = new int[stSize];
    }

    private void UpdateStallDetector(BattleObservationView obs, int selfCell, long nowMs) {
        var curDir = BotSpaceTimeGrid.DirToIndex(_plannedMove);
        if (curDir < 0) {
            _stallTrackDir = -1;
            _stallTrackPosX = obs.SelfPosX;
            _stallTrackPosY = obs.SelfPosY;
            _stallTrackSinceMs = nowMs;
            return;
        }
        var movedPx = Math.Abs(obs.SelfPosX - _stallTrackPosX) + Math.Abs(obs.SelfPosY - _stallTrackPosY);
        if (curDir != _stallTrackDir || movedPx >= 2) {
            _stallTrackDir = curDir;
            _stallTrackPosX = obs.SelfPosX;
            _stallTrackPosY = obs.SelfPosY;
            _stallTrackSinceMs = nowMs;
            return;
        }
        var spd = Math.Max(obs.SelfSpeedPxPerSec, 60L);
        var thresholdMs = Math.Clamp(((40_000L / spd) + 120L), 260L, 600L);
        if (_pushPlanner.IsActivePushInProgress(obs, obs.SelfGridRow, obs.SelfGridCol, curDir)) {
            thresholdMs = Math.Max(thresholdMs, obs.BoxPushHoldMs + 500L);
        }
        if (nowMs - _stallTrackSinceMs >= thresholdMs) {
            _blockedCell = selfCell;
            _blockedDir = curDir;
            _blockedUntilMs = nowMs + 1_000L;
            _lastPlanAtMs = nowMs - _params.ReplanIntervalMs;
            _stallTrackSinceMs = nowMs;
        }
    }

    // 发育需求度 `0f..1f`：开局低泡/低威力/低速时接近 1.0，成型后趋近 0.0。
    private float ComputeFarmNeed(BattleObservationView obs) {
        var bombRatio = Math.Clamp(((float)(obs.SelfBombCapacity) / Math.Max(Math.Min(obs.SelfMaxBombCapacity, 4), 1)), 0f, 1f);
        var powerRatio = Math.Clamp(((float)(obs.SelfBombPower) / Math.Max(Math.Min(obs.SelfMaxBombPower, 4), 1)), 0f, 1f);
        var speedGap = Math.Max((obs.SelfMaxSpeedLevel - obs.SelfSpeedLevel), 0);
        var speedRatio = Math.Clamp((1f - speedGap / 3f), 0f, 1f);
        var progress = 0.45f * bombRatio + 0.30f * powerRatio + 0.25f * speedRatio;
        return Math.Clamp((1f - progress), 0f, 1f);
    }

    // 基于自身当前属性与上限计算单个地面道具的边际价值（0 表示无用/满配跳过，兼顾单口袋主动道具覆盖保护）。
    private int MarginalItemValue(BattleObservationView obs, BattleItemCategory cat, int itemType, bool separatedByBarrier) {
        if (obs.SelfCannotEatItem) return 0;
        var heldKind = obs.SelfActiveItemKind;
        var heldCount = obs.SelfActiveItemCount;
        var groundKind = BattleAttrCatalog.ActiveItemKindOf(itemType);
        // 被铁丝网/墙体隔离且已手持弹簧鞋时，拒绝捡取其他主动道具或载具（骑乘会禁止起跳）以免破坏过河能力
        if (separatedByBarrier && heldKind == ActiveItemKind.Spring && heldCount > 0 &&
                    ((BattleAttrCatalog.IsPocketActiveItem(itemType) && groundKind != ActiveItemKind.Spring) ||
                        cat == BattleItemCategory.Vehicle)) {
            return 0;
        }
        // 已持有支持的四大主动道具时，不要主动捡取暂不支持的其他口袋消耗品以免被顶掉
        if (_supportedActiveKinds.Contains(heldKind)&& heldCount > 0 && groundKind == ActiveItemKind.Other) {
            return 0;
        }
        if (cat == BattleItemCategory.Bomb) {
            var cur = obs.SelfBombCapacity;
            var max = obs.SelfMaxBombCapacity;
            return (cur >= max ? 0 : ((cur) switch { 1 => 2500, 2 => 2000, 3 => 1500, 4 => 1000, _ => 600 }));
        }
        else if (cat == BattleItemCategory.Speed) {
            var gap = obs.SelfMaxSpeedLevel - obs.SelfSpeedLevel;
            return (gap <= 0 ? 0 : ((gap >= 3 ? 2400 : (gap == 2 ? 1850 : 1300))));
        }
        else if (cat == BattleItemCategory.MaxSpeed) {
            return (obs.SelfSpeedLevel < obs.SelfMaxSpeedLevel ? 2700 : 0);
        }
        else if (cat == BattleItemCategory.Power) {
            var cur2 = obs.SelfBombPower;
            var max2 = obs.SelfMaxBombPower;
            return (cur2 >= max2 ? 0 : ((cur2) switch { 1 => 2100, 2 => 1700, 3 => 1250, 4 => 850, _ => 450 }));
        }
        else if (cat == BattleItemCategory.MaxPower) {
            return (obs.SelfBombPower < obs.SelfMaxBombPower ? 2550 : 0);
        }
        else if (cat == BattleItemCategory.Superman) {
            return (obs.SelfBombCapacity < obs.SelfMaxBombCapacity ||
                                obs.SelfBombPower < obs.SelfMaxBombPower ||
                                obs.SelfSpeedLevel < obs.SelfMaxSpeedLevel ? 3200 : 0);
        }
        else if (cat == BattleItemCategory.Vehicle) {
            if (obs.SelfIsRiding) return 0;
            var ship = BattleAttrCatalog.ShipSpecForItem(itemType);
            return ((Func<int>)(() => {
            if (ship == null) {
            return 1400;
            } else {
            var shipPx = BattleAttrCatalog.SpeedLevelToPxPerSec(ship.SpeedLevel);
            return ((ship.CanPassBox ? 2500 : (shipPx >= obs.SelfSpeedPxPerSec ? 2100 : 700)));
            }
            }))();
        }
        else if (cat == BattleItemCategory.Spring) {
            return ((separatedByBarrier && heldKind != ActiveItemKind.Spring ? 4500 : (separatedByBarrier && heldCount < 2 ? 2200 : (heldKind == ActiveItemKind.None ? 1350 : (heldKind == ActiveItemKind.Spring && heldCount < 3 ? 550 : 450)))));
        }
        else if (cat == BattleItemCategory.Shield) {
            return ((heldKind == ActiveItemKind.None ? 1450 : (heldKind == ActiveItemKind.Shield && heldCount < 2 ? 600 : (heldKind == ActiveItemKind.Dart ? 700 : 350))));
        }
        else if (cat == BattleItemCategory.Needle) {
            return ((heldKind == ActiveItemKind.None ? 1350 : (heldKind == ActiveItemKind.Needle ? 0 : (heldKind == ActiveItemKind.Dart ? 600 : 300))));
        }
        else if (cat == BattleItemCategory.Dart) {
            return ((heldKind == ActiveItemKind.None ? 1200 : (heldKind == ActiveItemKind.Dart && heldCount < 3 ? 450 : 250)));
        }
        else if (cat == BattleItemCategory.Kick) {
            return (!obs.SelfCanKick ? 1100 : 0);
        }
        else if (cat == BattleItemCategory.Punch) {
            return (!obs.SelfCanPunch ? 950 : 0);
        }
        else if (cat == BattleItemCategory.Special) {
            return (_supportedActiveKinds.Contains(heldKind)&& heldCount > 0 ? 0 : 400);
        }
        else if ((cat == BattleItemCategory.Lucci) || (cat == BattleItemCategory.Other)) {
            return 0;
        }
        throw new InvalidOperationException(); // 龟速载具虽然能挡一次伤害，但太慢不值得大绕路
    }

    private void BuildMarginalItemField(BattleObservationView obs, int cols, int cellCount, int stepMs, bool separatedByBarrier) {
        Array.Fill(_itemField, 0, 0, (cellCount) - (0));
        Array.Fill(_avoidOverwriteItem, false, 0, (cellCount) - (0));
        _hasAvoidOverwriteItems = false;
        if (obs.SelfCannotEatItem) return;
        var heldKind = obs.SelfActiveItemKind;
        var heldCount = obs.SelfActiveItemCount;
        Array.Fill(_bfsInQueue, false, 0, (cellCount) - (0));
        var head = 0;
        var tail = 0;
        var qSize = 0;
        var n = obs.GroundItemCount;
        for (int i = 0, iLimit = n; i < iLimit; i++) {
            var r = obs.GroundItemRowAt(i);
            var c = obs.GroundItemColAt(i);
            if (!obs.InBounds(r, c)) continue;
            var cell = r * cols + c;
            if (_grid.Terrain[cell] != BotSpaceTimeGrid.TerrainEmpty) continue;
            var cat = obs.GroundItemCategoryAt(i);
            var itemType = obs.GroundItemTypeAt(i);
            var groundKind = BattleAttrCatalog.ActiveItemKindOf(itemType);
            var overwritesCriticalSpring = separatedByBarrier && heldKind == ActiveItemKind.Spring && heldCount > 0 &&
                            ((BattleAttrCatalog.IsPocketActiveItem(itemType) && groundKind != ActiveItemKind.Spring) ||
                                cat == BattleItemCategory.Vehicle);
            var overwritesWithUnsupported = _supportedActiveKinds.Contains(heldKind)&& heldCount > 0 &&
                            groundKind == ActiveItemKind.Other;
            if (overwritesCriticalSpring || overwritesWithUnsupported) {
                _avoidOverwriteItem[cell] = true;
                _hasAvoidOverwriteItems = true;
                continue;
            }
            var valueValue = MarginalItemValue(obs, cat, itemType, separatedByBarrier);
            if (valueValue <= 0) continue;
            // 若该道具很快就要被水柱烧毁，折减价值，避免白跑一趟
            var danger = obs.DangerAt(r, c);
            var adjValue = ((danger >= 0 && danger <= stepMs) ? valueValue / 3 : valueValue);
            if (adjValue > _itemField[cell]) {
                _itemField[cell] = adjValue;
                if (!_bfsInQueue[cell]) {
                    _bfsInQueue[cell] = true;
                    _bfsQueue[tail] = cell;
                    tail = (tail + 1 == cellCount ? 0 : tail + 1);
                    qSize++;
                }
            }
        }
        var rows = _grid.Rows;
        var decay = _params.ItemDecayPerStep;
        while (qSize > 0) {
            var cur = _bfsQueue[head];
            head = (head + 1 == cellCount ? 0 : head + 1);
            qSize--;
            _bfsInQueue[cur] = false;
            var nextVal = _itemField[cur] - decay;
            if (nextVal <= 0) continue;
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_grid.Terrain[nCell] == BotSpaceTimeGrid.TerrainEmpty &&
                                    _grid.BombAtCell[nCell] < 0 &&
                                    nextVal > _itemField[nCell]) {
                    _itemField[nCell] = nextVal;
                    if (!_bfsInQueue[nCell]) {
                        _bfsInQueue[nCell] = true;
                        _bfsQueue[tail] = nCell;
                        tail = (tail + 1 == cellCount ? 0 : tail + 1);
                        qSize++;
                    }
                }
            }
        }
    }

    // 计算多箱发育价值场：仅对存在局域逃生通道的空地按“一泡能炸多少个未爆箱子”打分并向外扩散。
    private void BuildBoxYieldField(BattleObservationView obs, int cols, int cellCount, float farmNeed, int stepMs, bool canPassBox) {
        Array.Fill(_boxField, 0, 0, (cellCount) - (0));
        if (obs.SelfActiveBombs >= obs.SelfBombCapacity) return;
        Array.Fill(_bfsInQueue, false, 0, (cellCount) - (0));
        var power = obs.SelfBombPower;
        var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 150), 350);
        var maxEscapeSteps = Math.Clamp(((fuseMs - 250) / Math.Max(stepMs, 100)), 2, 10);
        var scale = (0.35f + 0.95f * farmNeed) * (_params.BoxFarmWeightPct / 100f);
        var head = 0;
        var tail = 0;
        var qSize = 0;
        for (int cell = 0, cellLimit = cellCount; cell < cellLimit; cell++) {
            if (_grid.Terrain[cell] != BotSpaceTimeGrid.TerrainEmpty || _grid.BombAtCell[cell] >= 0) continue;
            var hits = _grid.CountNewBoxesHitAt(cell, power);
            if (hits <= 0) continue;
            // 过滤放泡后必死的口袋中心格，避免它与唯一安全放泡邻格抢分拉平
            if (!_grid.HasLocalEscapeForBomb(cell, power, maxEscapeSteps, canPassBox, avoidObstacles: false)) continue;
            var baseValue = ((hits) switch { 1 => 460, 2 => 960, 3 => 1420, _ => 1820 });
            var score = (int)((baseValue * scale));
            if (score > _boxField[cell]) {
                _boxField[cell] = score;
                if (!_bfsInQueue[cell]) {
                    _bfsInQueue[cell] = true;
                    _bfsQueue[tail] = cell;
                    tail = (tail + 1 == cellCount ? 0 : tail + 1);
                    qSize++;
                }
            }
        }
        var rows = _grid.Rows;
        while (qSize > 0) {
            var cur = _bfsQueue[head];
            head = (head + 1 == cellCount ? 0 : head + 1);
            qSize--;
            _bfsInQueue[cur] = false;
            var nextVal = _boxField[cur] - 180;
            if (nextVal <= 0) continue;
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_grid.Terrain[nCell] == BotSpaceTimeGrid.TerrainEmpty &&
                                    _grid.BombAtCell[nCell] < 0 &&
                                    nextVal > _boxField[nCell]) {
                    _boxField[nCell] = nextVal;
                    if (!_bfsInQueue[nCell]) {
                        _bfsInQueue[nCell] = true;
                        _bfsQueue[tail] = nCell;
                        tail = (tail + 1 == cellCount ? 0 : tail + 1);
                        qSize++;
                    }
                }
            }
        }
    }

    // 预测未受困敌方的短距安全逃生走廊，标出包抄咽喉格（Intercept Field）。
    private void BuildEnemyInterceptField(int cols, int cellCount) {
        Array.Fill(_interceptField, 0, 0, (cellCount) - (0));
        var rows = _grid.Rows;
        for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
            if (_enemyTrapped[i]) continue;
            var ec = _enemyCells[i];
            Array.Fill(_enemyBfsDist, InfDist, 0, (cellCount) - (0));
            _enemyBfsDist[ec] = 0;
            var head = 0;
            var tail = 0;
            _bfsQueue[tail++] = ec;
            while (head < tail) {
                var cur = _bfsQueue[head++];
                var dist = _enemyBfsDist[cur];
                if (dist >= 5) continue;
                var r = cur / cols;
                var c = cur % cols;
                for (int d = 0, dLimit = 4; d < dLimit; d++) {
                    var nr = r + BotSpaceTimeGrid.DirDr[d];
                    var nc = c + BotSpaceTimeGrid.DirDc[d];
                    if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                    var nCell = nr * cols + nc;
                    if (_enemyBfsDist[nCell] != InfDist) continue;
                    if (_grid.Terrain[nCell] != BotSpaceTimeGrid.TerrainEmpty || _grid.BombAtCell[nCell] >= 0) continue;
                    _enemyBfsDist[nCell] = dist + 1;
                    _bfsQueue[tail++] = nCell;
                }
            }
            // 对敌人 1..4 步可达的逃生格打封口分：出路越少（咽喉/死角入口）封口价值越高
            for (int k = 1, kLimit = tail; k < kLimit; k++) {
                var cell = _bfsQueue[k];
                var d = _enemyBfsDist[cell];
                if (!(d >= 1 && d <= 4)) continue;
                var exits = _grid.CountEscapeDirs(cell, 0, canPassBox: false, avoidObstacles: false);
                var bonus = _params.InterceptBonus - d * 75;
                if ((exits >= 1 && exits <= 2)) {
                    bonus += _params.ChokepointBonus;
                }
                if (bonus > _interceptField[cell]) {
                    _interceptField[cell] = bonus;
                }
            }
        }
    }

    private void CollectEntities(BattleObservationView obs, int cols) {
        _enemyCount = 0;
        _allyCount = 0;
        var selfSlot = obs.SelfSlotId;
        var selfTeam = obs.SelfTeamId;
        for (int slot = 0, slotLimit = DomainConstants.MaxSessionSlots; slot < slotLimit; slot++) {
            if (slot == selfSlot || !obs.SlotHasSeat(slot) || !obs.SlotIsAlive(slot)) continue;
            var r = obs.SlotGridRow(slot);
            var c = obs.SlotGridCol(slot);
            if (!obs.InBounds(r, c)) continue;
            var cell = r * cols + c;
            if (obs.SlotTeamId(slot) == selfTeam) {
                _allyCells[_allyCount] = cell;
                _allyTrapped[_allyCount] = obs.SlotIsTrapped(slot);
                _allyTrappedRemMs[_allyCount] = obs.SlotTrappedRemainingMs(slot);
                _allyCount++;
            } else {
                _enemyCells[_enemyCount] = cell;
                _enemyTrapped[_enemyCount] = obs.SlotIsTrapped(slot);
                _enemyTrappedRemMs[_enemyCount] = obs.SlotTrappedRemainingMs(slot);
                _enemySpeedPx[_enemyCount] = obs.SlotSpeedPxPerSec(slot);
                _enemyCount++;
            }
        }
    }

    private void ComputeEnemyDistBfs(int cols, int cellCount) {
        Array.Fill(_distToEnemy, InfDist, 0, (cellCount) - (0));
        var head = 0;
        var tail = 0;
        for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
            var ec = _enemyCells[i];
            if (_distToEnemy[ec] != 0) {
                _distToEnemy[ec] = 0;
                _bfsQueue[tail++] = ec;
            }
        }
        var rows = _grid.Rows;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var nd = _distToEnemy[cur] + 1;
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_grid.Terrain[nCell] == BotSpaceTimeGrid.TerrainEmpty && _distToEnemy[nCell] == InfDist) {
                    _distToEnemy[nCell] = nd;
                    _bfsQueue[tail++] = nCell;
                }
            }
        }
    }

    private void ComputeWalkCostDijkstra(BotSpaceTimeGrid g, int cols, int cellCount, bool allowBarbedWire = false) {
        Array.Fill(_walkCost, InfWalkCost, 0, (cellCount) - (0));
        Array.Fill(_walkVisited, false, 0, (cellCount) - (0));
        for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
            _walkCost[_enemyCells[i]] = 0;
        }
        var rows = g.Rows;
        for (int iter = 0, iterLimit = cellCount; iter < iterLimit; iter++) {
            var u = -1;
            var best = InfWalkCost;
            for (int cValue = 0, cValueLimit = cellCount; cValue < cValueLimit; cValue++) {
                if (!_walkVisited[cValue] && _walkCost[cValue] < best) {
                    best = _walkCost[cValue];
                    u = cValue;
                }
            }
            if (u < 0) break;
            _walkVisited[u] = true;
            var stepCost = ((g.Terrain[u] == BotSpaceTimeGrid.TerrainBarbedWire ? 6 : (g.Terrain[u] == BotSpaceTimeGrid.TerrainBox && g.BoxDestroyMs[u] == BotSpaceTimeGrid.InfTime ? 4 : 1)));
            var r = u / cols;
            var c = u % cols;
            var cand = best + stepCost;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var v = nr * cols + nc;
                var tv = g.Terrain[v];
                var blocked = (allowBarbedWire ? tv == BotSpaceTimeGrid.TerrainWall : BotSpaceTimeGrid.BlocksMove(tv));
                if (!blocked && cand < _walkCost[v]) {
                    _walkCost[v] = cand;
                }
            }
        }
    }

    private void ComputeSafeDistBfs(BotSpaceTimeGrid g, int cols, int cellCount, bool canPassBox) {
        Array.Fill(_safeDist, InfDist, 0, (cellCount) - (0));
        var head = 0;
        var tail = 0;
        for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
            if (g.Terrain[c] == BotSpaceTimeGrid.TerrainEmpty &&
                            !g.IsUnsafeBucketRange(c, 0, 2) &&
                            g.CountEscapeDirs(c, 0, canPassBox, avoidObstacles: true) >= 3) {
                _safeDist[c] = 0;
                _bfsQueue[tail++] = c;
            }
        }
        var rows = g.Rows;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var nd = _safeDist[cur] + 1;
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_safeDist[nCell] != InfDist) continue;
                if (BotSpaceTimeGrid.BlocksMove(g.Terrain[nCell])) continue;
                if (g.Terrain[nCell] == BotSpaceTimeGrid.TerrainBox && !canPassBox) continue;
                if (g.BombAtCell[nCell] >= 0) continue;
                _safeDist[nCell] = nd;
                _bfsQueue[tail++] = nCell;
            }
        }
    }

    private void BuildStaticScores(BotSpaceTimeGrid g, int bombPower, float farmNeed, bool canPlaceBomb) {
        var rows = g.Rows;
        var cols = g.Cols;
        var cellCount = g.CellCount;
        var centerR = rows / 2;
        var centerC = cols / 2;
        var chaseScale = 0.65f + 0.60f * (1f - farmNeed);
        var safeMargin = (bombPower < 2 ? 2 : 1);
        for (int cell = 0, cellLimit = cellCount; cell < cellLimit; cell++) {
            var r = cell / cols;
            var c = cell % cols;
            var minEnemyManh = 1000;
            var trappedBonus = 0;
            var lineBonus = 0;
            var lTrapBonus = 0;
            for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                var ec = _enemyCells[i];
                var er = ec / cols;
                var ecol = ec % cols;
                var drAbs = Math.Abs(r - er);
                var dcAbs = Math.Abs(c - ecol);
                var manh = drAbs + dcAbs;
                if (manh < minEnemyManh) minEnemyManh = manh;
                if (_enemyTrapped[i]) {
                    var b = 4600 - 240 * manh;
                    if (b > trappedBonus) trappedBonus = b;
                } else {
                    if ((manh >= 1 && manh <= bombPower)&& (r == er || c == ecol)) {
                        if (IsClearLine(g, r, c, er, ecol)) {
                            lineBonus = _params.LinePressureBonus;
                        }
                    } else if ((drAbs >= 1 && drAbs <= 2)&& (dcAbs >= 1 && dcAbs <= 2)&& canPlaceBomb) {
                        var b = 150 - 25 * (drAbs + dcAbs);
                        if (b > lTrapBonus) lTrapBonus = b;
                    }
                }
            }
            var score = 0;
            if (minEnemyManh <= 999) {
                var d = (_distToEnemy[cell] < InfDist ? _distToEnemy[cell] : _walkCost[cell]);
                if (d < InfWalkCost) {
                    var effChaseScale = (_preferWireBreakout ? Math.Max(chaseScale, 1.45f) : chaseScale);
                    score += (int)(((_params.EnemyChaseBase - _params.EnemyChaseStepDecay * d) * effChaseScale));
                }
            }
            // 控中逼角：偏向棋盘中心抢占制高点，把对手挤向边缘死角
            var centerDist = Math.Abs(r - centerR) + Math.Abs(c - centerC);
            score += (Math.Max((14 - centerDist), 0) * 12);
            // 道具边际场 + 多箱发育场 + 敌方封口场（手持弹簧破网期压低边角刷箱吸引，直奔铁丝网）
            score += _itemField[cell];
            score += (_preferWireBreakout ? _boxField[cell] / 3 : _boxField[cell]);
            score += (int)((_interceptField[cell] * chaseScale));
            if (trappedBonus > 0) {
                score += trappedBonus;
            } else if (minEnemyManh < safeMargin) {
                score -= 220 * (safeMargin - minEnemyManh);
            }
            score += lineBonus + lTrapBonus;
            // 地面陷阱罚分
            if (g.HasObstacle[cell]) {
                score -= _params.ObstaclePenalty;
            }
            _cellStaticScore[cell] = score;
        }
    }

    private bool IsClearLine(BotSpaceTimeGrid g, int r0, int c0, int r1, int c1) {
        var dr = Math.Clamp((r1 - r0), -1, 1);
        var dc = Math.Clamp((c1 - c0), -1, 1);
        var r = r0 + dr;
        var c = c0 + dc;
        while (r != r1 || c != c1) {
            var idx = r * g.Cols + c;
            if (g.Terrain[idx] != BotSpaceTimeGrid.TerrainEmpty) return false;
            r += dr;
            c += dc;
        }
        return true;
    }

    private bool RunScoreCells(BotSpaceTimeGrid g, int startCell, int stepMs, int startPosX, int startPosY, long speedPx, int minBucket, int maxBucket, bool requireEscapeAtEnd, bool scoringMode, bool inDangerMode, int invulnBuckets, bool canPassBox, bool avoidObstacles, bool canPlaceBombFlag, int bombPower, float farmNeed, int prevDirIdx, int startBlockedMask, int startBucket = 0, bool avoidOverwrite = false) {
        _scFound = false;
        _scBestDir = -1;
        _scFallbackDir = -1;
        _scVisitedCells = 0;
        _scBestScore = int.MinValue;
        _scBestEscapeDirs = 0;
        var cellCount = g.CellCount;
        var cols = g.Cols;
        var rows = g.Rows;
        if (!(startCell >= 0 && startCell < cellCount)) return false;
        var cappedMaxBucket = Math.Clamp(maxBucket, 0, MaxSearchBucket);
        var cappedStartBucket = Math.Clamp(startBucket, 0, cappedMaxBucket);
        var stepBuckets = Math.Max(((stepMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
        var effectiveInvuln = (scoringMode ? invulnBuckets : 0);
        if (scoringMode && !inDangerMode) {
            BuildStaticScores(g, bombPower, farmNeed, canPlaceBomb: canPlaceBombFlag);
        }
        var stateLimit = cellCount * (cappedMaxBucket + 1);
        Array.Fill(_stVisited, (byte)(0), 0, (stateLimit) - (0));
        Array.Fill(_cellReached, false, 0, (cellCount) - (0));
        if (effectiveInvuln <= cappedStartBucket && g.IsUnsafeBucketRange(startCell, cappedStartBucket, cappedStartBucket)) {
            return false;
        }
        // 预计算起点连续原地等待可安全维持到的最大桶号，防止 FIFO 队列中“走出再走回起点”的绕路抢占 WAIT_MARK 等待链
        var pureWaitMaxBucket = cappedStartBucket;
        {
            var wb = cappedStartBucket + 1;
            while (wb <= cappedMaxBucket) {
                var cf = Math.Max(wb - 1, effectiveInvuln);
                if (cf <= wb && g.IsUnsafeBucketRange(startCell, cf, wb)) break;
                pureWaitMaxBucket = wb;
                wb++;
            }
        }
        var startState = startCell + cappedStartBucket * cellCount;
        _stVisited[startState] = StartMark;
        var head = 0;
        var tail = 0;
        _stQueue[tail++] = startState;
        var maxSeenBucket = -1;
        var latestBucket = Math.Min(((g.LatestEventMs + 99) / BotSpaceTimeGrid.BucketMs), cappedMaxBucket);
        while (head < tail) {
            var state = _stQueue[head++];
            var bucket = state / cellCount;
            var cell = state - bucket * cellCount;
            var mark = (int)(_stVisited[state]);
            var firstDir = (mark == (int)(StartMark) || mark == (int)(WaitMark) ? -1 : (mark - 1));
            if (bucket > maxSeenBucket) {
                maxSeenBucket = bucket;
                _scFallbackDir = firstDir;
            }
            var endCheckBucket = Math.Min(Math.Max(latestBucket, bucket), cappedMaxBucket);
            if (bucket >= minBucket) {
                var escapeDirs = g.CountEscapeDirs(cell, bucket, canPassBox, avoidObstacles: false);
                var escapeOk = !requireEscapeAtEnd || escapeDirs > 0;
                if (escapeOk) {
                    var validGoal = true;
                    if (scoringMode) {
                        var checkStart = Math.Max(bucket, effectiveInvuln);
                        if (checkStart <= endCheckBucket && g.IsUnsafeBucketRange(cell, checkStart, endCheckBucket)) {
                            validGoal = false;
                        }
                    }
                    if (validGoal) {
                        if (!_cellReached[cell]) {
                            _cellReached[cell] = true;
                            _scVisitedCells++;
                        }
                        int score = default!;
                        if (scoringMode) {
                            if (inDangerMode) {
                                score = escapeDirs * 180 - bucket * 65;
                                if (escapeDirs < 2) score -= 450;
                                var sd = _safeDist[cell];
                                if (sd < InfDist) score -= 95 * Math.Min(sd, 12);
                                if (g.HasObstacle[cell]) score -= 220;
                            } else {
                                // 仅在局部存在近敌或水泡威胁时保留全额死角/安全距离惩罚，避免无威胁封路期在安全中心死锁
                                var localThreat = _distToEnemy[cell] <= LocalThreatDist || g.CellBombMask[cell] != 0L;
                                if (localThreat) {
                                    score = _cellStaticScore[cell] + escapeDirs * 70 - bucket * 3;
                                    if (escapeDirs < 2) score -= 200;
                                    var sd = _safeDist[cell];
                                    if (sd < InfDist) score -= 45 * Math.Min(sd, 12);
                                } else {
                                    score = _cellStaticScore[cell] + escapeDirs * 20 - bucket * 3;
                                    if (escapeDirs < 2) score -= 25;
                                    var sd = _safeDist[cell];
                                    if (sd < InfDist) score -= 10 * Math.Min(sd, 12);
                                }
                            }
                            if ((prevDirIdx >= 0 && prevDirIdx <= 3)&& (firstDir >= 0 && firstDir <= 3)) {
                                if (firstDir == prevDirIdx) score += _params.DirInertiaBonus; else if (firstDir == BotSpaceTimeGrid.OppositeDirIndex(prevDirIdx)) score -= _params.DirInertiaBonus;
                            }
                            if (firstDir < 0) score -= 18;
                        } else {
                            score = -bucket;
                        }
                        if (!_scFound || score > _scBestScore) {
                            _scFound = true;
                            _scBestScore = score;
                            _scBestDir = firstDir;
                            _scBestEscapeDirs = escapeDirs;
                        }
                    }
                }
            }
            var isOriginStart = cell == startCell && firstDir < 0;
            var checkFrom = Math.Max(bucket, effectiveInvuln);
            var r = cell / cols;
            var c = cell % cols;
            var timeMs = bucket * BotSpaceTimeGrid.BucketMs;
            // 1) 原地等待 1 桶
            var waitBucket = bucket + 1;
            if (waitBucket <= cappedMaxBucket) {
                var safeStay = checkFrom > waitBucket || !g.IsUnsafeBucketRange(cell, checkFrom, waitBucket);
                if (safeStay) {
                    var nextState = cell + waitBucket * cellCount;
                    if ((int)(_stVisited[nextState]) == 0) {
                        _stVisited[nextState] = (mark == (int)(StartMark) ? WaitMark : (byte)(mark));
                        _stQueue[tail++] = nextState;
                    }
                }
            }
            // 2) 四向移动（起始格按真实剩余像素距离算首步耗时）
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                if (isOriginStart && (startBlockedMask & (1 << d)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                int moveBuckets;
                if (isOriginStart && startPosX >= 0) {
                    var fMs = BotSpaceTimeGrid.FirstStepTimeMs(startPosX, startPosY, nr, nc, speedPx);
                    moveBuckets = Math.Max(((fMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
                } else {
                    moveBuckets = stepBuckets;
                }
                var nextBucket = bucket + moveBuckets;
                if (nextBucket > cappedMaxBucket) continue;
                var nCell = nr * cols + nc;
                if (nCell == startCell && firstDir >= 0 && nextBucket <= pureWaitMaxBucket) continue;
                if (avoidOverwrite && _avoidOverwriteItem[nCell]) continue;
                if (!g.IsPassableAt(nCell, timeMs, canPassBox, avoidObstacles)) continue;
                if (checkFrom <= nextBucket) {
                    if (g.IsUnsafeBucketRange(cell, checkFrom, nextBucket)) continue;
                    var entryMargin = (scoringMode && !inDangerMode && g.CellBombMask[nCell] != 0L ? 4 : 0);
                    var nCheckEnd = Math.Min((nextBucket + entryMargin), cappedMaxBucket);
                    if (g.IsUnsafeBucketRange(nCell, checkFrom, nCheckEnd)) continue;
                }
                var nextState = nCell + nextBucket * cellCount;
                if ((int)(_stVisited[nextState]) == 0) {
                    _stVisited[nextState] = (mark == (int)(StartMark) ? (byte)((d + 1)) : (byte)(mark));
                    _stQueue[tail++] = nextState;
                }
            }
        }
        return _scFound;
    }

    //
    // 紧贴爆点且量化 BFS 无解时的像素级兜底逃生：优先跨入最近的安全邻格，
    // 避免因 100ms 桶向上取整悲观估计而在距安全格仅数像素处原地等死。
    //
    private int PickEmergencyEscapeDir(BotSpaceTimeGrid g, int selfCell, int selfPosX, int selfPosY, long selfSpeedPx, bool canPassBox, int blockMask, bool onlyImmediateSafe) {
        var rows = g.Rows;
        var cols = g.Cols;
        var r = selfCell / cols;
        var c = selfCell % cols;
        var bestDir = -1;
        var bestScore = int.MinValue;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            if ((blockMask & (1 << d)) != 0) continue;
            var nr = r + BotSpaceTimeGrid.DirDr[d];
            var nc = c + BotSpaceTimeGrid.DirDc[d];
            if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
            var nCell = nr * cols + nc;
            if (!g.IsPassableAt(nCell, 0, canPassBox, avoidObstacles: false)) continue;
            if (g.CellFlameRemMs[nCell] > 0) continue;
            var moveMs = BotSpaceTimeGrid.FirstStepTimeMs(selfPosX, selfPosY, nr, nc, selfSpeedPx);
            var safeEver = !g.IsUnsafeEver(nCell);
            if (onlyImmediateSafe && !safeEver) continue;
            var score = ((safeEver ? 10_000 - moveMs : (!g.IsUnsafeMsRange(nCell, 0, moveMs) ? 5_000 - moveMs : 1_000 - moveMs)));
            if (score > bestScore) {
                bestScore = score;
                bestDir = d;
            }
        }
        return bestDir;
    }

    // 紧急时空 BFS：精确按 `trappedRemainingMs` 判断能否在爆泡前安全赶到救队友或补刀敌人。
    private int SearchUrgentTrappedTarget(BotSpaceTimeGrid g, int startCell, int stepMs, int startPosX, int startPosY, long speedPx, bool canPassBox, int invulnBuckets, int startBlockedMask, bool targetAllies) {
        var hasTarget = false;
        if (targetAllies) {
            for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
                if (_allyTrapped[i]) {
                    hasTarget = true;
                    break;
                }
            }
        } else {
            for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                if (_enemyTrapped[i]) {
                    hasTarget = true;
                    break;
                }
            }
        }
        if (!hasTarget) return -2;
        var cellCount = g.CellCount;
        var cols = g.Cols;
        var rows = g.Rows;
        var maxUrgentBucket = 35; // 最长 3.5s 内可达才紧急冲刺
        var stepBuckets = Math.Max(((stepMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
        if (invulnBuckets == 0 && g.IsUnsafeBucketRange(startCell, 0, 0)) return -2;
        Array.Fill(_stVisited, (byte)(0), 0, (cellCount * (maxUrgentBucket + 1)) - (0));
        _stVisited[startCell] = StartMark;
        var head = 0;
        var tail = 0;
        _stQueue[tail++] = startCell;
        var bestDir = -2;
        var bestBucket = int.MaxValue;
        while (head < tail) {
            var state = _stQueue[head++];
            var bucket = state / cellCount;
            var cell = state - bucket * cellCount;
            var mark = (int)(_stVisited[state]);
            var firstDir = (mark == (int)(StartMark) || mark == (int)(WaitMark) ? -1 : (mark - 1));
            var arrivalMs = bucket * BotSpaceTimeGrid.BucketMs;
            if (targetAllies) {
                for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
                    if (_allyTrapped[i] && _allyCells[i] == cell) {
                        var rem = _allyTrappedRemMs[i];
                        if (rem <= 0L || arrivalMs + 250L < rem) {
                            var safeEnd = Math.Min((bucket + 6), BotSpaceTimeGrid.MaxBucketIndex);
                            var checkFrom2 = Math.Max(bucket, invulnBuckets);
                            if ((checkFrom2 > safeEnd || !g.IsUnsafeBucketRange(cell, checkFrom2, safeEnd)) &&
                                                            g.CountEscapeDirs(cell, bucket, canPassBox, avoidObstacles: false) > 0 &&
                                                            bucket < bestBucket) {
                                bestBucket = bucket;
                                bestDir = firstDir;
                            }
                        }
                    }
                }
            } else {
                for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                    if (_enemyTrapped[i] && _enemyCells[i] == cell) {
                        var rem = _enemyTrappedRemMs[i];
                        if (rem <= 0L || arrivalMs + 250L < rem) {
                            var safeEnd = Math.Min((bucket + 6), BotSpaceTimeGrid.MaxBucketIndex);
                            var checkFrom2 = Math.Max(bucket, invulnBuckets);
                            if ((checkFrom2 > safeEnd || !g.IsUnsafeBucketRange(cell, checkFrom2, safeEnd)) &&
                                                            g.CountEscapeDirs(cell, bucket, canPassBox, avoidObstacles: false) > 0 &&
                                                            bucket < bestBucket) {
                                bestBucket = bucket;
                                bestDir = firstDir;
                            }
                        }
                    }
                }
            }
            if (bucket >= bestBucket) continue;
            var isOriginStart = cell == startCell && firstDir < 0;
            var checkFrom = Math.Max(bucket, invulnBuckets);
            var r = cell / cols;
            var c = cell % cols;
            var wb = bucket + 1;
            if (wb <= maxUrgentBucket && (checkFrom > wb || !g.IsUnsafeBucketRange(cell, checkFrom, wb))) {
                var ns = cell + wb * cellCount;
                if ((int)(_stVisited[ns]) == 0) {
                    _stVisited[ns] = (mark == (int)(StartMark) ? WaitMark : (byte)(mark));
                    _stQueue[tail++] = ns;
                }
            }
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                if (isOriginStart && (startBlockedMask & (1 << d)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                int moveBuckets;
                if (isOriginStart && startPosX >= 0) {
                    var fMs = BotSpaceTimeGrid.FirstStepTimeMs(startPosX, startPosY, nr, nc, speedPx);
                    moveBuckets = Math.Max(((fMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
                } else {
                    moveBuckets = stepBuckets;
                }
                var nb = bucket + moveBuckets;
                if (nb > maxUrgentBucket) continue;
                var nCell = nr * cols + nc;
                if (!g.IsPassableAt(nCell, arrivalMs, canPassBox, avoidObstacles: true)) continue;
                if (checkFrom <= nb &&
                                    (g.IsUnsafeBucketRange(cell, checkFrom, nb) || g.IsUnsafeBucketRange(nCell, checkFrom, nb))) {
                    continue;
                }
                var ns = nCell + nb * cellCount;
                if ((int)(_stVisited[ns]) == 0) {
                    _stVisited[ns] = (mark == (int)(StartMark) ? (byte)((d + 1)) : (byte)(mark));
                    _stQueue[tail++] = ns;
                }
            }
        }
        return bestDir;
    }

    //
    // 零分配“移动-再放泡”规划器：搜索 1..[MAX_BOMB_SITE_DIST] 步内的安全可达炸箱点，
    // 对 Top-[TOP_BOMB_CANDIDATES] 候选格做精确反事实模拟，验证不坑队友且自身可安全撤离后返回首步方向。
    //
    private int PlanMoveToBombSite(BattleObservationView obs, int selfCell, int stepMs, int selfPosX, int selfPosY, long selfSpeedPx, bool canPassBox, int invulnBuckets, float farmNeed, int blockMask, int walkCostBefore, bool allowBarbedWire, bool separatedByBarrier) {
        var rows = _grid.Rows;
        var cols = _grid.Cols;
        var cellCount = _grid.CellCount;
        var power = obs.SelfBombPower;
        var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 150), 350);
        var maxEscapeSteps = Math.Clamp(((fuseMs - 250) / Math.Max(stepMs, 100)), 2, 10);
        Array.Fill(_candDist, -1, 0, (cellCount) - (0));
        Array.Fill(_candFirstDir, -1, 0, (cellCount) - (0));
        Array.Fill(_candArriveMs, 0, 0, (cellCount) - (0));
        _candDist[selfCell] = 0;
        var head = 0;
        var tail = 0;
        _bfsQueue[tail++] = selfCell;
        var candCount = 0;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var d = _candDist[cur];
            var curArrive = _candArriveMs[cur];
            if (d > 0 && _grid.BombAtCell[cur] < 0 && !_grid.IsUnsafeEver(cur)) {
                var hits = _grid.CountNewBoxesHitAt(cur, power);
                if (hits > 0 && _grid.HasLocalEscapeForBomb(cur, power, maxEscapeSteps, canPassBox, avoidObstacles: false)) {
                    var prio = hits * 280 - d * 150;
                    if (candCount < TopBombCandidates) {
                        var pos = candCount;
                        while (pos > 0 && prio > _topCandPriorities[pos - 1]) {
                            _topCandPriorities[pos] = _topCandPriorities[pos - 1];
                            _topCandCells[pos] = _topCandCells[pos - 1];
                            pos--;
                        }
                        _topCandPriorities[pos] = prio;
                        _topCandCells[pos] = cur;
                        candCount++;
                    } else if (prio > _topCandPriorities[TopBombCandidates - 1]) {
                        var pos = TopBombCandidates - 1;
                        while (pos > 0 && prio > _topCandPriorities[pos - 1]) {
                            _topCandPriorities[pos] = _topCandPriorities[pos - 1];
                            _topCandCells[pos] = _topCandCells[pos - 1];
                            pos--;
                        }
                        _topCandPriorities[pos] = prio;
                        _topCandCells[pos] = cur;
                    }
                }
            }
            if (d >= MaxBombSiteDist) continue;
            var r = cur / cols;
            var c = cur % cols;
            var curBucket = curArrive / BotSpaceTimeGrid.BucketMs;
            for (int dir = 0, dirLimit = 4; dir < dirLimit; dir++) {
                if (d == 0 && (blockMask & (1 << dir)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[dir];
                var nc = c + BotSpaceTimeGrid.DirDc[dir];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_candDist[nCell] >= 0) continue;
                if (_hasAvoidOverwriteItems && _avoidOverwriteItem[nCell]) continue;
                if (!_grid.IsPassableAt(nCell, curArrive, canPassBox, avoidObstacles: true)) continue;
                var moveMs = (d == 0 ? BotSpaceTimeGrid.FirstStepTimeMs(selfPosX, selfPosY, nr, nc, selfSpeedPx) : stepMs);
                var nextArrive = curArrive + moveMs;
                var nextBucket = Math.Min(((nextArrive + 99) / BotSpaceTimeGrid.BucketMs), MaxSearchBucket);
                if (_grid.IsUnsafeBucketRange(cur, curBucket, nextBucket)) continue;
                if (_grid.IsUnsafeBucketRange(nCell, curBucket, nextBucket)) continue;
                _candDist[nCell] = d + 1;
                _candFirstDir[nCell] = (d == 0 ? dir : _candFirstDir[cur]);
                _candArriveMs[nCell] = nextArrive;
                _bfsQueue[tail++] = nCell;
            }
        }
        if (candCount == 0) return -1;
        var bestDir = -1;
        var bestScore = int.MinValue;
        var flameMs = (int)(obs.FlameWindowMs);
        for (int i = 0, iLimit = candCount; i < iLimit; i++) {
            var cand = _topCandCells[i];
            var dist = _candDist[cand];
            var arriveMs = _candArriveMs[cand];
            var arriveBucket = Math.Min(((arriveMs + 99) / BotSpaceTimeGrid.BucketMs), MaxSearchBucket - 10);
            var totalFuseMs = Math.Min((arriveMs + fuseMs), BotSpaceTimeGrid.MaxHorizonMs - flameMs);
            var fullHorizonBucket = Math.Min(((totalFuseMs + flameMs + 99) / BotSpaceTimeGrid.BucketMs + 1), MaxSearchBucket);
            var simOk = _simGrid.Build(
                            obs: obs,
                            extraCell1: cand,
                            extraPower1: power,
                            extraFuseMs1: totalFuseMs,
                            extraOwner1: obs.SelfSlotId
                        );
            if (!simOk) continue;
            var newBombIdx = _simGrid.BombCount - 1;
            ComputeSafeDistBfs(_simGrid, cols, cellCount, canPassBox);
            var hurtsAlly = WouldBurnCriticalGroundItem(obs, _simGrid, cols, newBombIdx, separatedByBarrier);
            if (!hurtsAlly) {
                for (int a = 0, aLimit = _allyCount; a < aLimit; a++) {
                    var aCell = _allyCells[a];
                    if (!IsAffectedByNewBomb(_grid, _simGrid, aCell, newBombIdx)) continue;
                    if (_allyTrapped[a]) {
                        hurtsAlly = true;
                        break;
                    }
                    var allyOk = RunScoreCells(
                                        g: _simGrid,
                                        startCell: aCell,
                                        stepMs: Math.Max(stepMs, 300),
                                        startPosX: -1,
                                        startPosY: -1,
                                        speedPx: _defaultAllySpeedPxPerSec,
                                        minBucket: fullHorizonBucket,
                                        maxBucket: MaxSearchBucket,
                                        requireEscapeAtEnd: true,
                                        scoringMode: false,
                                        inDangerMode: true,
                                        invulnBuckets: 0,
                                        canPassBox: false,
                                        avoidObstacles: false,
                                        canPlaceBombFlag: false,
                                        bombPower: 1,
                                        farmNeed: 0f,
                                        prevDirIdx: -1,
                                        startBlockedMask: 0
                                    );
                    if (!allyOk) {
                        hurtsAlly = true;
                        break;
                    }
                }
            }
            if (hurtsAlly) continue;
            var selfCanEscape = RunScoreCells(
                            g: _simGrid,
                            startCell: cand,
                            stepMs: stepMs,
                            startPosX: -1,
                            startPosY: -1,
                            speedPx: selfSpeedPx,
                            minBucket: arriveBucket,
                            maxBucket: MaxSearchBucket,
                            requireEscapeAtEnd: true,
                            scoringMode: true,
                            inDangerMode: true,
                            invulnBuckets: invulnBuckets,
                            canPassBox: canPassBox,
                            avoidObstacles: false,
                            canPlaceBombFlag: false,
                            bombPower: power,
                            farmNeed: farmNeed,
                            prevDirIdx: -1,
                            startBlockedMask: 0,
                            startBucket: arriveBucket,
                            avoidOverwrite: _hasAvoidOverwriteItems
                        );
            if (!selfCanEscape) continue;
            var escapeFreedom = _scBestEscapeDirs;
            var newBoxesDestroyed = 0;
            var chippedBoxes = 0;
            for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
                if (_simGrid.Terrain[c] == BotSpaceTimeGrid.TerrainBox) {
                    if (_simGrid.BoxDestroyMs[c] < _grid.BoxDestroyMs[c]) {
                        newBoxesDestroyed++;
                    } else if (_simGrid.SimBoxHp[c] < _grid.SimBoxHp[c]) {
                        chippedBoxes++;
                    }
                }
            }
            var boxProgressHalfUnits = newBoxesDestroyed * 2 + chippedBoxes;
            if (boxProgressHalfUnits == 0) continue;
            var walkSaved = 0;
            if (newBoxesDestroyed > 0 && walkCostBefore < InfWalkCost) {
                ComputeWalkCostDijkstra(_simGrid, cols, cellCount, allowBarbedWire: allowBarbedWire);
                walkSaved = Math.Max((walkCostBefore - _walkCost[selfCell]), 0);
            }
            var boxValue = (int)(((boxProgressHalfUnits * _params.BombBoxBaseScore * (0.65f + 0.75f * farmNeed)) / 2f)) +
                            walkSaved * 90;
            var minThreshold = (escapeFreedom <= 1 && _distToEnemy[cand] <= LocalThreatDist ? 420 : 120);
            if (boxValue < minThreshold) continue;
            var candScore = 1000 + boxValue - dist * 130;
            if (candScore > bestScore) {
                bestScore = candScore;
                bestDir = _candFirstDir[cand];
            }
        }
        return bestDir;
    }

    private bool WouldBurnCriticalGroundItem(BattleObservationView obs, BotSpaceTimeGrid sim, int cols, int newBombIdx, bool separatedByBarrier) {
        if (!separatedByBarrier || (obs.SelfActiveItemKind == ActiveItemKind.Spring && obs.SelfActiveItemCount > 0)) {
            return false;
        }
        var n = obs.GroundItemCount;
        for (int i = 0, iLimit = n; i < iLimit; i++) {
            if (obs.GroundItemCategoryAt(i) != BattleItemCategory.Spring) continue;
            var r = obs.GroundItemRowAt(i);
            var c = obs.GroundItemColAt(i);
            if (!obs.InBounds(r, c)) continue;
            if (IsAffectedByNewBomb(_grid, sim, r * cols + c, newBombIdx)) {
                return true;
            }
        }
        return false;
    }

    private bool IsAffectedByNewBomb(BotSpaceTimeGrid baseStats, BotSpaceTimeGrid sim, int cell, int newBombIdx) {
        if (sim.IsCellHitByBomb(cell, newBombIdx)) return true;
        return HasAcceleratedChainHit(baseStats, sim, cell);
    }

    private bool HasAcceleratedChainHit(BotSpaceTimeGrid baseStats, BotSpaceTimeGrid sim, int cell) {
        var mask = sim.CellBombMask[cell];
        if (mask == 0L) return false;
        var rem = mask;
        while (rem != 0L) {
            var idx = System.Numerics.BitOperations.TrailingZeroCount(rem);
            rem = rem & (rem - 1L);
            if (idx < baseStats.BombCount && sim.BombExplodeMs[idx] < baseStats.BombExplodeMs[idx]) {
                return true;
            }
        }
        return false;
    }

    public const string BrainId = "tactical";

    private const int MaxSearchBucket = 80;

    private const int LocalThreatDist = 6;

    private const int MaxBombSiteDist = 6;

    private const int TopBombCandidates = 4;

    private const int OscAnchorRadiusPx = 16;

    private const int OscClearDistPx = 18;

    private const long OscFlipWindowMs = 120L;

    private const long OscBlockMs = 320L;

    private const int InfDist = 1000;

    private const int InfWalkCost = 1000;

    private const byte StartMark = 6;

    private const byte WaitMark = 5;

    private static readonly long _defaultAllySpeedPxPerSec = BattleAttrCatalog.SpeedLevelToPxPerSec(5);

    private static readonly HashSet<ActiveItemKind> _supportedActiveKinds = new HashSet<ActiveItemKind> { ActiveItemKind.Dart, ActiveItemKind.Needle, ActiveItemKind.Spring, ActiveItemKind.Shield };

    private static readonly BotBattleIntent _idleIntent = new BotBattleIntent(BotMoveDirection.None, false);

    private static readonly BotBattleIntent _useItemNoMoveIntent = new BotBattleIntent(BotMoveDirection.None, false, useActiveItem: true);

    private static readonly BotBattleIntent[] _intentsNoBomb = Enumerable.Range(0, 5).Select(it => new BotBattleIntent(BotMoveDirection.Entries[it], false)).ToArray();

    private static readonly BotBattleIntent[] _intentsWithBomb = Enumerable.Range(0, 5).Select(it => new BotBattleIntent(BotMoveDirection.Entries[it], true)).ToArray();

    private static readonly BotBattleIntent[] _intentsUseItemNoBomb = Enumerable.Range(0, 25).Select(idx => new BotBattleIntent(move: BotMoveDirection.Entries[idx / 5], placeBomb: false, useActiveItem: true, activeItemDir: BotMoveDirection.Entries[idx % 5])).ToArray();

    private static readonly BotBattleIntent[] _intentsUseItemWithBomb = Enumerable.Range(0, 25).Select(idx => new BotBattleIntent(move: BotMoveDirection.Entries[idx / 5], placeBomb: true, useActiveItem: true, activeItemDir: BotMoveDirection.Entries[idx % 5])).ToArray();

    private static BotBattleIntent CachedIntent(BotMoveDirection dir, bool placeBomb) => (placeBomb ? _intentsWithBomb[dir.Ordinal] : _intentsNoBomb[dir.Ordinal]);

    private static BotBattleIntent CachedActiveIntent(BotMoveDirection dir, bool placeBomb, BotMoveDirection itemDir) {
        var idx = dir.Ordinal * 5 + itemDir.Ordinal;
        return (placeBomb ? _intentsUseItemWithBomb[idx] : _intentsUseItemNoBomb[idx]);
    }
}
