// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BasicBotBrain.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 基础核心战斗算法的干净零分配实现。
//
// 核心决策骨架：
// 1. [BotSpaceTimeGrid] 82 桶（100ms/桶）连锁 + 火焰前缀和危险图；
// 2. 多源 BFS 计算到地面良性道具距离（`distToItem`）、到敌方空地距离（`distToEnemy`）、
// 穿箱加权 Dijkstra（`walkCost`：空地=1、未炸箱=4、将炸箱=1）与安全距离场（`safeDist`）；
// 3. 时空 BFS 评分（逃生模式 vs 正常模式，权重常数与方向惯性）；
// 4. 3 秒内安全救受困队友专项时空 BFS；
// 5. 脚下放泡反事实前瞻（保护队友 + 自身逃生验证 + `200*新炸箱 + 12*敌人压缩格(+40封死) + 40*直击敌` 收益公式）；
// 6. 像素防卡死方向临时屏蔽（1200ms 黑名单）。
//
// - 支持任意棋盘尺寸（不再写死 13×15）
// - 按 `teamId != selfTeamId` 区分敌友
// - 全部状态每实例私有、基于虚拟时钟 `obs.nowMs`，完全线程安全、适配高速无头并发评测。
//
public sealed class BasicBotBrain : BotBrain {
    private readonly long _replanIntervalMs;

    private readonly long _bombCooldownMs;

    public BasicBotBrain(long replanIntervalMs = 100L, long bombCooldownMs = 500L) {
        _replanIntervalMs = replanIntervalMs;
        _bombCooldownMs = bombCooldownMs;
        Id = BrainId;
        _grid = new BotSpaceTimeGrid();
        _simGrid = new BotSpaceTimeGrid();
        _pushPlanner = new BotBoxPushPlanner();
        _activePlanner = new BotActiveItemPlanner();
        _bufCells = 0;
        _hasGoodItem = new bool[0];
        _avoidOverwriteItem = new bool[0];
        _hasAvoidOverwriteItems = false;
        _distToItem = new int[0];
        _distToEnemy = new int[0];
        _walkCost = new int[0];
        _walkVisited = new bool[0];
        _safeDist = new int[0];
        _cellStaticScore = new int[0];
        _bfsQueue = new int[0];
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
        _enemySpeedPx = new long[DomainConstants.MaxSessionSlots];
        _enemyReachBefore = new int[DomainConstants.MaxSessionSlots];
        _enemyCount = 0;
        _allyCells = new int[DomainConstants.MaxSessionSlots];
        _allyTrapped = new bool[DomainConstants.MaxSessionSlots];
        _allyCount = 0;
        _lastDirIdx = -1;
        _plannedMove = BotMoveDirection.None;
        _lastPlanAtMs = long.MinValue / 4;
        _lastBombAtMs = long.MinValue / 4;
        _lastBombCount = -1;
        _lastSelfCell = -1;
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
    }

    public string Id { get; }

    private readonly BotSpaceTimeGrid _grid;

    private readonly BotSpaceTimeGrid _simGrid;

    private readonly BotBoxPushPlanner _pushPlanner;

    private readonly BotActiveItemPlanner _activePlanner;

    // 每实例复用缓冲区（运行期零堆分配）
    private int _bufCells;

    private bool[] _hasGoodItem;

    private bool[] _avoidOverwriteItem;

    private bool _hasAvoidOverwriteItems;

    private int[] _distToItem;

    private int[] _distToEnemy;

    private int[] _walkCost;

    private bool[] _walkVisited;

    private int[] _safeDist;

    private int[] _cellStaticScore;

    private int[] _bfsQueue;

    private byte[] _stVisited;

    private int[] _stQueue;

    private bool[] _cellReached;

    private int[] _candDist;

    private int[] _candFirstDir;

    private int[] _candArriveMs;

    private readonly int[] _topCandCells;

    private readonly int[] _topCandPriorities;

    // 敌人 / 队友缓存（上限 8 槽）
    private readonly int[] _enemyCells;

    private readonly bool[] _enemyTrapped;

    private readonly long[] _enemySpeedPx;

    private readonly int[] _enemyReachBefore;

    private int _enemyCount;

    private readonly int[] _allyCells;

    private readonly bool[] _allyTrapped;

    private int _allyCount;

    // 上一轮决策与节流/防卡死状态
    private int _lastDirIdx;

    private BotMoveDirection _plannedMove;

    private long _lastPlanAtMs;

    private long _lastBombAtMs;

    private int _lastBombCount;

    private int _lastSelfCell;

    // 防卡死检测（对齐 AI_Think 4012..4078）
    private int _stallTrackPosX;

    private int _stallTrackPosY;

    private long _stallTrackSinceMs;

    private int _stallTrackDir;

    private int _blockedCell;

    private int _blockedDir;

    private long _blockedUntilMs;

    // ScoreCells 返回槽（零装箱）
    private bool _scFound;

    private int _scBestDir;

    private int _scFallbackDir;

    private int _scVisitedCells;

    private int _scBestScore;

    public void Reset() {
        _lastDirIdx = -1;
        _plannedMove = BotMoveDirection.None;
        _lastPlanAtMs = long.MinValue / 4;
        _lastBombAtMs = long.MinValue / 4;
        _lastBombCount = -1;
        _lastSelfCell = -1;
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
        // 防卡死检测
        UpdateStallDetector(obs, selfCell, nowMs);
        // 节流：若未满 replanIntervalMs 且世界未明显变化（格子未变、泡数未变、脚下与前方无突发危险），沿用上轮移动方向
        bool frontDangerImminent;
        if (_plannedMove != BotMoveDirection.None) {
            var fr = selfRow + _plannedMove.Dy;
            var fc = selfCol + _plannedMove.Dx;
            frontDangerImminent = obs.InBounds(fr, fc) && (obs.DangerAt(fr, fc) >= 0 && obs.DangerAt(fr, fc) <= 900);
        } else {
            frontDangerImminent = false;
        }
        var needReplan = nowMs - _lastPlanAtMs >= _replanIntervalMs ||
                    selfCell != _lastSelfCell ||
                    obs.BombCount != _lastBombCount ||
                    (obs.DangerAt(selfRow, selfCol) >= 0 && obs.DangerAt(selfRow, selfCol) <= 800)||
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
        // 1) 收集敌方 / 队友，先算穿箱 WalkCost 以便识别铁丝网隔断并保护弹簧鞋单口袋
        CollectEntities(obs, cols);
        ComputeEnemyDistBfs(cols, cellCount);
        ComputeWalkCostDijkstra(_grid, cols, cellCount, allowBarbedWire: false);
        var separatedByBarrier = _enemyCount > 0 && _walkCost[selfCell] >= InfWalkCost;
        var allowWireWalk = separatedByBarrier && obs.SelfActiveItemKind == ActiveItemKind.Spring && obs.SelfActiveItemCount > 0;
        if (allowWireWalk) {
            // 持有弹簧鞋且被铁丝网隔离时，允许 WalkCost 穿透铁丝网引导 Bot 直奔铁丝网边炸开阻挡箱并起跳
            ComputeWalkCostDijkstra(_grid, cols, cellCount, allowBarbedWire: true);
        }
        CollectGoodItems(obs, cols, cellCount, separatedByBarrier);
        // 2) 多源 BFS：道具距离、安全距离场
        var canPassBox = obs.SelfCanPassBox;
        ComputeItemDistBfs(cols, cellCount);
        ComputeSafeDistBfs(_grid, cols, cellCount, canPassBox);
        // 3) 基准时空评分
        var selfDangerNow = _grid.IsUnsafeEver(selfCell);
        var stepMs = BotSpaceTimeGrid.StepTimeMs(obs.SelfSpeedPxPerSec);
        var selfPosX = obs.SelfPosX;
        var selfPosY = obs.SelfPosY;
        var selfSpeedPx = obs.SelfSpeedPxPerSec;
        var invulnBuckets = Math.Clamp(((int)(obs.SelfInvulnRemainingMs) / BotSpaceTimeGrid.BucketMs), 0, 15);
        var canPlaceBomb = obs.SelfCanPlaceBombNow && (nowMs - _lastBombAtMs >= _bombCooldownMs);
        var blockMask = (nowMs < _blockedUntilMs && _blockedCell == selfCell && (_blockedDir >= 0 && _blockedDir <= 3) ? 1 << _blockedDir : 0);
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
                    canPlaceBombFlag: canPlaceBomb,
                    bombPower: obs.SelfBombPower,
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
                            canPlaceBombFlag: canPlaceBomb,
                            bombPower: obs.SelfBombPower,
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
        // 4) 若当前安全且有受困队友，优先尝试 3 秒内安全救人专项 BFS
        var rescuing = false;
        if (!selfDangerNow && baseFound && HasTrappedAlly()) {
            var rescueDir = SearchRescueAllyDir(
                            g: _grid,
                            startCell: selfCell,
                            stepMs: stepMs,
                            startPosX: selfPosX,
                            startPosY: selfPosY,
                            speedPx: selfSpeedPx,
                            canPassBox: canPassBox,
                            startBlockedMask: blockMask
                        );
            if (rescueDir >= -1) {
                chosenDir = rescueDir;
                rescuing = true;
            }
        }
        // 5) 放泡反事实前瞻（修补封路避险槽与多耐久箱剪枝）
        var walkCostBefore = _walkCost[selfCell];
        var hasOpenPathToEnemy = _distToEnemy[selfCell] < InfDist && HasUntrappedEnemy();
        var grabbingNearbySpring = separatedByBarrier && obs.SelfActiveItemKind != ActiveItemKind.Spring &&
                    (_distToItem[selfCell] >= 1 && _distToItem[selfCell] <= 4);
        if (!rescuing && !selfDangerNow && !grabbingNearbySpring && canPlaceBomb && _grid.BombAtCell[selfCell] < 0) {
            var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 200), 400);
            var horizonBucket = Math.Min(((fuseMs + (int)(obs.FlameWindowMs) + 99) / BotSpaceTimeGrid.BucketMs + 1), MaxSearchBucket);
            // 记录放泡前各敌人的可达格数（用于计算压缩量）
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
                                            minBucket: horizonBucket,
                                            maxBucket: horizonBucket,
                                            requireEscapeAtEnd: false,
                                            scoringMode: false,
                                            inDangerMode: false,
                                            invulnBuckets: 0,
                                            canPassBox: false,
                                            canPlaceBombFlag: false,
                                            bombPower: 1,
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
                // 5a) 保护队友及关键地面弹簧鞋：若新泡会烧毁过河所需的地面弹簧鞋或坑杀队友则放弃
                var hurtsAlly = WouldBurnCriticalGroundItem(obs, _simGrid, cols, newBombIdx, separatedByBarrier);
                if (!hurtsAlly) {
                    for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
                        var aCell = _allyCells[i];
                        var hitByNew = IsAffectedByNewBomb(_grid, _simGrid, aCell, newBombIdx);
                        if (!hitByNew) continue;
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
                                                minBucket: horizonBucket,
                                                maxBucket: MaxSearchBucket,
                                                requireEscapeAtEnd: true,
                                                scoringMode: false,
                                                inDangerMode: true,
                                                invulnBuckets: 0,
                                                canPassBox: false,
                                                canPlaceBombFlag: false,
                                                bombPower: 1,
                                                prevDirIdx: -1,
                                                startBlockedMask: 0
                                            );
                        if (!allyOk) {
                            hurtsAlly = true;
                            break;
                        }
                    }
                }
                // 5b) 自身逃生验证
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
                                            canPlaceBombFlag: false,
                                            bombPower: obs.SelfBombPower,
                                            prevDirIdx: _lastDirIdx,
                                            startBlockedMask: blockMask,
                                            avoidOverwrite: _hasAvoidOverwriteItems
                                        );
                    if (selfCanEscape) {
                        var escapeDir = _scBestDir;
                        // 统计新炸毁箱数与多耐久箱受击数
                        var newBoxes = 0;
                        var chippedBoxes = 0;
                        for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
                            if (_simGrid.Terrain[c] == BotSpaceTimeGrid.TerrainBox) {
                                if (_simGrid.BoxDestroyMs[c] < _grid.BoxDestroyMs[c]) {
                                    newBoxes++;
                                } else if (_simGrid.SimBoxHp[c] < _grid.SimBoxHp[c]) {
                                    chippedBoxes++;
                                }
                            }
                        }
                        var boxHits = newBoxes + chippedBoxes;
                        // 统计敌人可达格压缩量与直接覆盖数
                        var enemyCompress = 0;
                        var directHits = 0;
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
                                                            minBucket: horizonBucket,
                                                            maxBucket: horizonBucket,
                                                            requireEscapeAtEnd: false,
                                                            scoringMode: false,
                                                            inDangerMode: false,
                                                            invulnBuckets: 0,
                                                            canPassBox: false,
                                                            canPlaceBombFlag: false,
                                                            bombPower: 1,
                                                            prevDirIdx: -1,
                                                            startBlockedMask: 0
                                                        );
                            var after = _scVisitedCells;
                            var before = _enemyReachBefore[i];
                            var delta = Math.Max((before - after), 0);
                            enemyCompress += delta;
                            if (before > 0 && after == 0) {
                                enemyCompress += 40;
                            }
                            if (_simGrid.IsCellHitByBomb(eCell, newBombIdx)) {
                                directHits++;
                            }
                        }
                        // 剪枝：若已有通敌路径且无战斗压迫则不盲炸箱；
                        // 若仍处于封路状态且炸的是侧边避险箱/多耐久箱（未直接降低 walkCost），降权放行而非清零，防止口袋死锁
                        var effBoxes = newBoxes;
                        var sideAlcoveBoxes = chippedBoxes;
                        if (boxHits > 0 && enemyCompress == 0 && directHits == 0) {
                            var reducesWalkCost = newBoxes > 0;
                            if (reducesWalkCost && walkCostBefore < InfWalkCost) {
                                ComputeWalkCostDijkstra(
                                                                    _simGrid,
                                                                    cols,
                                                                    cellCount,
                                                                    allowBarbedWire: allowWireWalk
                                                                );
                                if (_walkCost[selfCell] >= walkCostBefore) {
                                    reducesWalkCost = false;
                                }
                            }
                            if (hasOpenPathToEnemy) {
                                effBoxes = 0;
                                sideAlcoveBoxes = 0;
                            } else if (!reducesWalkCost) {
                                effBoxes = 0;
                                sideAlcoveBoxes = boxHits;
                            }
                        }
                        var bombScore = 200 * effBoxes + 60 * sideAlcoveBoxes + 12 * enemyCompress + 40 * directHits;
                        if (bombScore > 0) {
                            shouldPlaceBomb = true;
                            chosenDir = escapeDir;
                            _lastBombAtMs = nowMs;
                        }
                    }
                }
            }
        }
        // 5.5) 移动-再放泡规划（Move-Then-Bomb）：破解“安全中心格放泡必死、唯一合法放泡格在 1..6 步外”的互锁
        var sealedNeedBreakout = !hasOpenPathToEnemy && obs.SelfActiveBombs == 0 && _distToItem[selfCell] == InfDist;
        if (!rescuing && !selfDangerNow && canPlaceBomb && !shouldPlaceBomb && !hasOpenPathToEnemy &&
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
                            blockMask: blockMask,
                            walkCostBefore: walkCostBefore,
                            allowBarbedWire: allowWireWalk,
                            separatedByBarrier: separatedByBarrier
                        );
            if ((moveToBombDir >= 0 && moveToBombDir <= 3)) {
                chosenDir = moveToBombDir;
            }
        }
        // 5.6) 主动推可移动箱子规划（仅在真正锁闭困局、受困目标破壁或无路兜底时触发，避免干扰正常走位）
        if (!rescuing && !selfDangerNow && !shouldPlaceBomb && !canPassBox && _grid.MovableBoxCount > 0) {
            var hasTrappedTarget = HasTrappedAlly();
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
                }
            }
        }
        // 5.7) 主动道具进攻与跨障规划（飞镖狙爆 + 弹簧鞋跨越 Camp 铁丝网/隔离障）
        if (!selfDangerNow && !shouldUseActiveItem) {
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
            if (!shouldUseActiveItem && !rescuing && (!shouldPlaceBomb || separatedByBarrier) &&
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
                    }
                }
            }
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
        _hasGoodItem = new bool[cellCount];
        _avoidOverwriteItem = new bool[cellCount];
        _distToItem = new int[cellCount];
        _distToEnemy = new int[cellCount];
        _walkCost = new int[cellCount];
        _walkVisited = new bool[cellCount];
        _safeDist = new int[cellCount];
        _cellStaticScore = new int[cellCount];
        _bfsQueue = new int[cellCount];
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
        var thresholdMs = Math.Clamp(((40_000L / spd) + 150L), 300L, 700L);
        if (_pushPlanner.IsActivePushInProgress(obs, obs.SelfGridRow, obs.SelfGridCol, curDir)) {
            thresholdMs = Math.Max(thresholdMs, obs.BoxPushHoldMs + 500L);
        }
        if (nowMs - _stallTrackSinceMs >= thresholdMs) {
            _blockedCell = selfCell;
            _blockedDir = curDir;
            _blockedUntilMs = nowMs + 1_200L;
            _lastPlanAtMs = nowMs - _replanIntervalMs;
            _stallTrackSinceMs = nowMs;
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
                _allyCount++;
            } else {
                _enemyCells[_enemyCount] = cell;
                _enemyTrapped[_enemyCount] = obs.SlotIsTrapped(slot);
                _enemySpeedPx[_enemyCount] = obs.SlotSpeedPxPerSec(slot);
                _enemyCount++;
            }
        }
    }

    private void CollectGoodItems(BattleObservationView obs, int cols, int cellCount, bool separatedByBarrier) {
        Array.Fill(_hasGoodItem, false, 0, (cellCount) - (0));
        Array.Fill(_avoidOverwriteItem, false, 0, (cellCount) - (0));
        _hasAvoidOverwriteItems = false;
        if (obs.SelfCannotEatItem) return;
        var heldKind = obs.SelfActiveItemKind;
        var heldCount = obs.SelfActiveItemCount;
        var n = obs.GroundItemCount;
        // 若被铁丝网隔离且尚未持有弹簧鞋、场上已有地面弹簧鞋，则优先锁定弹簧鞋直奔过河
        var preferOnlySpring = false;
        if (separatedByBarrier && heldKind != ActiveItemKind.Spring) {
            for (int i = 0, iLimit = n; i < iLimit; i++) {
                if (obs.GroundItemCategoryAt(i) == BattleItemCategory.Spring) {
                    var r = obs.GroundItemRowAt(i);
                    var c = obs.GroundItemColAt(i);
                    if (obs.InBounds(r, c) && _grid.Terrain[r * cols + c] == BotSpaceTimeGrid.TerrainEmpty) {
                        preferOnlySpring = true;
                        break;
                    }
                }
            }
        }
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
            if (cat == BattleItemCategory.Other || cat == BattleItemCategory.Lucci) continue;
            if (preferOnlySpring && cat != BattleItemCategory.Spring) continue;
            _hasGoodItem[cell] = true;
        }
    }

    private bool HasTrappedAlly() {
        for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
            if (_allyTrapped[i]) return true;
        }
        return false;
    }

    private bool HasUntrappedEnemy() {
        for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
            if (!_enemyTrapped[i]) return true;
        }
        return false;
    }

    private void ComputeItemDistBfs(int cols, int cellCount) {
        Array.Fill(_distToItem, InfDist, 0, (cellCount) - (0));
        var head = 0;
        var tail = 0;
        for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
            if (_hasGoodItem[c] && _grid.Terrain[c] == BotSpaceTimeGrid.TerrainEmpty) {
                _distToItem[c] = 0;
                _bfsQueue[tail++] = c;
            }
        }
        var rows = _grid.Rows;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var nd = _distToItem[cur] + 1;
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_grid.Terrain[nCell] == BotSpaceTimeGrid.TerrainEmpty && _distToItem[nCell] == InfDist) {
                    _distToItem[nCell] = nd;
                    _bfsQueue[tail++] = nCell;
                }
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
                            g.CountEscapeDirs(c, 0, canPassBox, avoidObstacles: false) >= 3) {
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
                if (g.Terrain[nCell] != BotSpaceTimeGrid.TerrainEmpty && !canPassBox) continue;
                if (BotSpaceTimeGrid.BlocksMove(g.Terrain[nCell])) continue;
                if (g.BombAtCell[nCell] >= 0) continue;
                _safeDist[nCell] = nd;
                _bfsQueue[tail++] = nCell;
            }
        }
    }

    private void BuildStaticScores(BotSpaceTimeGrid g, bool canPlaceBombFlag, int bombPower) {
        var rows = g.Rows;
        var cols = g.Cols;
        var cellCount = g.CellCount;
        var safeMargin = (bombPower < 2 ? 2 : 1);
        for (int cell = 0, cellLimit = cellCount; cell < cellLimit; cell++) {
            var r = cell / cols;
            var c = cell % cols;
            var minEnemyManh = 1000;
            var trappedChaseBonus = 0;
            var lineAimBonus = 0;
            for (int i = 0, iLimit = _enemyCount; i < iLimit; i++) {
                var ec = _enemyCells[i];
                var er = ec / cols;
                var ecol = ec % cols;
                var manh = Math.Abs(r - er) + Math.Abs(c - ecol);
                if (manh < minEnemyManh) minEnemyManh = manh;
                if (_enemyTrapped[i]) {
                    var bonus = 3000 - 180 * manh;
                    if (bonus > trappedChaseBonus) trappedChaseBonus = bonus;
                } else if ((manh >= 2 && manh <= bombPower)&& (r == er || c == ecol)) {
                    // 直线无阻挡瞄准加成（+90）
                    if (IsClearLine(g, r, c, er, ecol)) {
                        lineAimBonus = 90;
                    }
                }
            }
            var minBoxManh = 1000;
            if (canPlaceBombFlag) {
                for (int bc = 0, bcLimit = cellCount; bc < bcLimit; bc++) {
                    if (g.Terrain[bc] == BotSpaceTimeGrid.TerrainBox && g.BoxDestroyMs[bc] == BotSpaceTimeGrid.InfTime) {
                        var manh = Math.Abs(r - bc / cols) + Math.Abs(c - bc % cols);
                        if (manh < minBoxManh) minBoxManh = manh;
                    }
                }
            }
            var score = 0;
            if (minEnemyManh <= 999) {
                var d = (_distToEnemy[cell] < InfDist ? _distToEnemy[cell] : _walkCost[cell]);
                if (d < InfWalkCost) {
                    score += 4000 - 300 * d;
                }
            }
            var itemD = _distToItem[cell];
            if (itemD < InfDist) {
                var itemBonus = 2600 - 300 * itemD;
                if ((itemD == 4 || itemD == 5) && minEnemyManh < 1000) {
                    itemBonus = 900;
                }
                score += itemBonus;
            }
            if (trappedChaseBonus > 0) {
                score += trappedChaseBonus;
            } else if (minEnemyManh < safeMargin) {
                score -= 220 * (safeMargin - minEnemyManh);
            }
            score += lineAimBonus;
            if (canPlaceBombFlag && minBoxManh <= 999) {
                score += 500 - 30 * minBoxManh;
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

    //
    // 核心时空 BFS `AI_ScoreCells`（零分配）。
    // 状态压缩为 `state = cell + cellCount * bucket`。
    //
    private bool RunScoreCells(BotSpaceTimeGrid g, int startCell, int stepMs, int startPosX, int startPosY, long speedPx, int minBucket, int maxBucket, bool requireEscapeAtEnd, bool scoringMode, bool inDangerMode, int invulnBuckets, bool canPassBox, bool canPlaceBombFlag, int bombPower, int prevDirIdx, int startBlockedMask, int startBucket = 0, bool avoidOverwrite = false) {
        _scFound = false;
        _scBestDir = -1;
        _scFallbackDir = -1;
        _scVisitedCells = 0;
        _scBestScore = int.MinValue;
        var cellCount = g.CellCount;
        var cols = g.Cols;
        var rows = g.Rows;
        if (!(startCell >= 0 && startCell < cellCount)) return false;
        var cappedMaxBucket = Math.Clamp(maxBucket, 0, MaxSearchBucket);
        var cappedStartBucket = Math.Clamp(startBucket, 0, cappedMaxBucket);
        var stepBuckets = Math.Max(((stepMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
        var effectiveInvuln = (scoringMode ? invulnBuckets : 0);
        if (scoringMode && !inDangerMode) {
            BuildStaticScores(g, canPlaceBombFlag, bombPower);
        }
        var stateLimit = cellCount * (cappedMaxBucket + 1);
        Array.Fill(_stVisited, (byte)(0), 0, (stateLimit) - (0));
        Array.Fill(_cellReached, false, 0, (cellCount) - (0));
        if (effectiveInvuln <= cappedStartBucket && g.IsUnsafeBucketRange(startCell, cappedStartBucket, cappedStartBucket)) {
            return false;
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
            var firstDir = (mark == (int)(StartMark) || mark == (int)(WaitMark) ? -1 : (mark - 1)); // -1=原地, 0..3=方向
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
                                score = escapeDirs * 160 - bucket * 60;
                                if (escapeDirs < 2) score -= 400;
                                var sd = _safeDist[cell];
                                if (sd < InfDist) score -= 90 * Math.Min(sd, 12);
                            } else {
                                // 仅在局部存在近敌或水泡威胁时保留全额死角/安全距离惩罚，避免无威胁封路期在交叉口死锁
                                var localThreat = _distToEnemy[cell] <= LocalThreatDist || g.CellBombMask[cell] != 0L;
                                if (localThreat) {
                                    score = _cellStaticScore[cell] + escapeDirs * 65 - bucket * 2;
                                    if (escapeDirs < 2) score -= 180;
                                    var sd = _safeDist[cell];
                                    if (sd < InfDist) score -= 45 * Math.Min(sd, 12);
                                } else {
                                    score = _cellStaticScore[cell] + escapeDirs * 20 - bucket * 2;
                                    if (escapeDirs < 2) score -= 25;
                                    var sd = _safeDist[cell];
                                    if (sd < InfDist) score -= 10 * Math.Min(sd, 12);
                                }
                            }
                            if ((prevDirIdx >= 0 && prevDirIdx <= 3)&& (firstDir >= 0 && firstDir <= 3)) {
                                if (firstDir == prevDirIdx) score += 6; else if (firstDir == BotSpaceTimeGrid.OppositeDirIndex(prevDirIdx)) score -= 6;
                            }
                            if (firstDir < 0) score -= 12;
                        } else {
                            score = -bucket;
                        }
                        if (!_scFound || score > _scBestScore) {
                            _scFound = true;
                            _scBestScore = score;
                            _scBestDir = firstDir;
                        }
                    }
                }
            }
            // 展开 5 个动作：原地等待 (d = -1) + 4 个方向 (d = 0..3)
            // 只要尚未离开起始格（firstDir < 0），不论已等待几桶，迈出第一步都必须计入 alignBuckets 与 startBlockedMask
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
            // 2) 四向移动（起始格按真实像素距离算首步耗时）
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
                if (avoidOverwrite && _avoidOverwriteItem[nCell]) continue;
                if (!g.IsPassableAt(nCell, timeMs, canPassBox, avoidObstacles: false)) continue;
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

    // 3 秒内安全奔向受困队友的专项时空 BFS（返回 -2 表示无解，-1 表示原地，0..3 表示方向）。
    private int SearchRescueAllyDir(BotSpaceTimeGrid g, int startCell, int stepMs, int startPosX, int startPosY, long speedPx, bool canPassBox, int startBlockedMask) {
        var cellCount = g.CellCount;
        var cols = g.Cols;
        var rows = g.Rows;
        var maxRescueBucket = 30;
        var stepBuckets = Math.Max(((stepMs + 99) / BotSpaceTimeGrid.BucketMs), 1);
        if (g.IsUnsafeBucketRange(startCell, 0, 0)) return -2;
        Array.Fill(_stVisited, (byte)(0), 0, (cellCount * (maxRescueBucket + 1)) - (0));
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
            for (int i = 0, iLimit = _allyCount; i < iLimit; i++) {
                if (_allyTrapped[i] && _allyCells[i] == cell) {
                    var safeEnd = Math.Min((bucket + 8), BotSpaceTimeGrid.MaxBucketIndex);
                    if (!g.IsUnsafeBucketRange(cell, bucket, safeEnd) &&
                                            g.CountEscapeDirs(cell, bucket, canPassBox, avoidObstacles: false) > 0 &&
                                            bucket < bestBucket) {
                        bestBucket = bucket;
                        bestDir = firstDir;
                    }
                }
            }
            var isOriginStart = cell == startCell && firstDir < 0;
            var r = cell / cols;
            var c = cell % cols;
            var timeMs = bucket * BotSpaceTimeGrid.BucketMs;
            var wb = bucket + 1;
            if (wb <= maxRescueBucket && !g.IsUnsafeBucketRange(cell, bucket, wb)) {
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
                if (nb > maxRescueBucket) continue;
                var nCell = nr * cols + nc;
                if (!g.IsPassableAt(nCell, timeMs, canPassBox, avoidObstacles: false)) continue;
                if (g.IsUnsafeBucketRange(cell, bucket, nb) || g.IsUnsafeBucketRange(nCell, bucket, nb)) continue;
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
    private int PlanMoveToBombSite(BattleObservationView obs, int selfCell, int stepMs, int selfPosX, int selfPosY, long selfSpeedPx, bool canPassBox, int invulnBuckets, int blockMask, int walkCostBefore, bool allowBarbedWire, bool separatedByBarrier) {
        var rows = _grid.Rows;
        var cols = _grid.Cols;
        var cellCount = _grid.CellCount;
        var power = obs.SelfBombPower;
        var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 200), 400);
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
                    var prio = hits * 240 - d * 150;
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
                if (!_grid.IsPassableAt(nCell, curArrive, canPassBox, avoidObstacles: false)) continue;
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
            var horizonBucket = Math.Min(((totalFuseMs + flameMs + 99) / BotSpaceTimeGrid.BucketMs + 1), MaxSearchBucket);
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
                                        minBucket: horizonBucket,
                                        maxBucket: MaxSearchBucket,
                                        requireEscapeAtEnd: true,
                                        scoringMode: false,
                                        inDangerMode: true,
                                        invulnBuckets: 0,
                                        canPassBox: false,
                                        canPlaceBombFlag: false,
                                        bombPower: 1,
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
                            canPlaceBombFlag: false,
                            bombPower: power,
                            prevDirIdx: -1,
                            startBlockedMask: 0,
                            startBucket: arriveBucket,
                            avoidOverwrite: _hasAvoidOverwriteItems
                        );
            if (!selfCanEscape) continue;
            var newBoxes = 0;
            var chippedBoxes = 0;
            for (int c = 0, cLimit = cellCount; c < cLimit; c++) {
                if (_simGrid.Terrain[c] == BotSpaceTimeGrid.TerrainBox) {
                    if (_simGrid.BoxDestroyMs[c] < _grid.BoxDestroyMs[c]) {
                        newBoxes++;
                    } else if (_simGrid.SimBoxHp[c] < _grid.SimBoxHp[c]) {
                        chippedBoxes++;
                    }
                }
            }
            if (newBoxes == 0 && chippedBoxes == 0) continue;
            var walkSaved = 0;
            if (newBoxes > 0 && walkCostBefore < InfWalkCost) {
                ComputeWalkCostDijkstra(_simGrid, cols, cellCount, allowBarbedWire: allowBarbedWire);
                walkSaved = Math.Max((walkCostBefore - _walkCost[selfCell]), 0);
            }
            var primaryBoxes = (walkSaved > 0 || walkCostBefore >= InfWalkCost ? newBoxes : 0);
            var sideBoxes = (primaryBoxes > 0 ? chippedBoxes : (newBoxes + chippedBoxes));
            var candScore = 1000 + 220 * primaryBoxes + 70 * sideBoxes + walkSaved * 90 - dist * 120;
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

    public const string BrainId = "basic";

    private const int MaxSearchBucket = 80;

    private const int LocalThreatDist = 6;

    private const int MaxBombSiteDist = 6;

    private const int TopBombCandidates = 4;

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
