// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BotBoxPushPlanner.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 零堆分配、线程隔离的可移动箱子推动规划器（每个 [BasicBotBrain] / [TacticalBotBrain] 实例独享）。
//
// 覆盖三大高收益推箱场景（并避免在常规开荒/战斗期抢夺战术走位）：
// 1. **绝境推箱逃生**（[planEmergencyPushDir]）：常规时空逃生无解时，顶开紧邻可移动箱子钻入安全格（含箱体位移对水柱遮挡的精确反事实模拟）；
// 2. **真正锁闭困局破局**（`isBoxedIn`）：无通敌通路、全连通域无安全放泡位、自身无活跃泡且连通域边界无即将炸开的箱子
// （典型如 Patrit14 `(7,4)` / `(7,10)` 等 1×1 锁闭点、高威力直廊与窄道连续多推），允许先步行 1..[MAX_PUSH_STAND_DIST] 步到位再推箱；
// 3. **受困目标破壁与无路兜底**：推箱直通当前不可达的受困队友（救人）或近距受困敌人（补刀），以及封路期无合法移动方向时的兜底开路。
//
// 内置防抖与安全护栏：
// - 站在推箱格但垂直轴有像素偏移时先归位至本格中心，避免触发 `tryAlignOrNudgeInPlace` 把角色拐角滑回邻格导致高频抽搐；
// - 非绝境破局时拒绝压毁目标格上的良性地面道具；
// - 记录最近一次推箱 `(from -> dst)`，[ANTI_UNDO_MS] 窗口内禁止反向推回原位，杜绝来回推箱死循环；
// - 验证推箱不会使自身或队友陷入水柱/零出路绝境。
//
internal sealed class BotBoxPushPlanner {
    public BotBoxPushPlanner() {
        _bufCells = 0;
        _reachDist = new int[0];
        _reachFirstDir = new int[0];
        _reachArriveMs = new int[0];
        _bfsQueue = new int[0];
        _simVisited = new bool[0];
        _simDist = new int[0];
        _simQueue = new int[0];
        _simWalkCost = new int[0];
        _simWalkVisited = new bool[0];
        _baseReachable = new bool[0];
        _candStand = new int[TopPushCandidates];
        _candDir = new int[TopPushCandidates];
        _candBox = new int[TopPushCandidates];
        _candDst = new int[TopPushCandidates];
        _candPrio = new int[TopPushCandidates];
        _candCrushesItem = new bool[TopPushCandidates];
        _lastPushFromCell = -1;
        _lastPushDstCell = -1;
        _lastPushAtMs = long.MinValue / 4;
        OutFirstDir = -1;
        OutScore = int.MinValue;
        OutIsMustBreakout = false;
        OutIsImmediatePush = false;
    }

    private int _bufCells;

    private int[] _reachDist;

    private int[] _reachFirstDir;

    private int[] _reachArriveMs;

    private int[] _bfsQueue;

    private bool[] _simVisited;

    private int[] _simDist;

    private int[] _simQueue;

    private int[] _simWalkCost;

    private bool[] _simWalkVisited;

    private bool[] _baseReachable;

    // Top-K 候选缓存（零装箱）
    private readonly int[] _candStand;

    private readonly int[] _candDir;

    private readonly int[] _candBox;

    private readonly int[] _candDst;

    private readonly int[] _candPrio;

    private readonly bool[] _candCrushesItem;

    // 防反向推回历史
    private int _lastPushFromCell;

    private int _lastPushDstCell;

    private long _lastPushAtMs;

    // 零装箱结果输出槽
    public int OutFirstDir { get; private set; }

    public int OutScore { get; private set; }

    public bool OutIsMustBreakout { get; private set; }

    public bool OutIsImmediatePush { get; private set; }

    public void Reset() {
        _lastPushFromCell = -1;
        _lastPushDstCell = -1;
        _lastPushAtMs = long.MinValue / 4;
        ClearOutput();
    }

    private void ClearOutput() {
        OutFirstDir = -1;
        OutScore = int.MinValue;
        OutIsMustBreakout = false;
        OutIsImmediatePush = false;
    }

    private void EnsureBuffers(int cellCount) {
        if (_bufCells >= cellCount) return;
        _bufCells = cellCount;
        _reachDist = new int[cellCount];
        _reachFirstDir = new int[cellCount];
        _reachArriveMs = new int[cellCount];
        _bfsQueue = new int[cellCount];
        _simVisited = new bool[cellCount];
        _simDist = new int[cellCount];
        _simQueue = new int[cellCount];
        _simWalkCost = new int[cellCount];
        _simWalkVisited = new bool[cellCount];
        _baseReachable = new bool[cellCount];
    }

    //
    // 判断角色当前沿 `dirIdx` 是否正在顶住一个可推动（或刚推完正在滑行）的可移动箱子。
    // 用于避免大脑的防卡死检测在 180ms 蓄力 / 300ms 滑行窗口内误把推箱方向拉黑。
    //
    public bool IsActivePushInProgress(BattleObservationView obs, int selfRow, int selfCol, int dirIdx) {
        if (!(dirIdx >= 0 && dirIdx <= 3)|| obs.SelfCanPassBox) return false;
        var boxR = selfRow + BotSpaceTimeGrid.DirDr[dirIdx];
        var boxC = selfCol + BotSpaceTimeGrid.DirDc[dirIdx];
        if (!obs.InBounds(boxR, boxC) || !obs.IsMovableBox(boxR, boxC)) return false;
        var dirEnum = BotSpaceTimeGrid.DirEnums[dirIdx];
        if (obs.SelfCanPushMovableBox(boxR, boxC, dirEnum)) return true;
        return obs.BoxSlideRemainingMsAt(boxR, boxC) > 0 && CanTargetAcceptSlidingBox(obs, boxR, boxC, dirEnum);
    }

    //
    // 危险期常规时空逃生无解时的兜底推箱逃生：检查紧邻四向是否有可推箱子，
    // 推开后能否在引爆前钻入空出的箱位（或经其逃往相邻安全格）。
    //
    public int PlanEmergencyPushDir(BattleObservationView obs, BotSpaceTimeGrid grid, BotSpaceTimeGrid simGrid, int selfCell, int selfPosX, int selfPosY, long selfSpeedPx, int stepMs, int invulnBuckets, int blockMask) {
        if (obs.SelfCanPassBox || grid.MovableBoxCount == 0) return -1;
        var rows = grid.Rows;
        var cols = grid.Cols;
        if (!(selfCell >= 0 && selfCell < grid.CellCount)) return -1;
        var selfR = selfCell / cols;
        var selfC = selfCell % cols;
        var spd = Math.Max(selfSpeedPx, 60L);
        var alignPx = Math.Abs(selfPosX - selfC * 40) + Math.Abs(selfPosY - (selfR * 40 + 39));
        var alignMs = (alignPx == 0 ? 0 : (int)(((alignPx * 1000L + spd - 1L) / spd)));
        var pushHoldMs = Math.Max((int)(obs.BoxPushHoldMs), 0);
        var invulnMs = invulnBuckets * BotSpaceTimeGrid.BucketMs;
        var bestDir = -1;
        var bestScore = int.MinValue;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            if ((blockMask & (1 << d)) != 0) continue;
            var dr = BotSpaceTimeGrid.DirDr[d];
            var dc = BotSpaceTimeGrid.DirDc[d];
            var boxR = selfR + dr;
            var boxC = selfC + dc;
            if (!(boxR >= 0 && boxR < rows)|| !(boxC >= 0 && boxC < cols)) continue;
            var boxCell = boxR * cols + boxC;
            if (!grid.IsMovableBox[boxCell]) continue;
            var dirEnum = BotSpaceTimeGrid.DirEnums[d];
            if (!obs.SelfCanPushMovableBox(boxR, boxC, dirEnum)) continue;
            var dstR = boxR + dr;
            var dstC = boxC + dc;
            if (!(dstR >= 0 && dstR < rows)|| !(dstC >= 0 && dstC < cols)) continue;
            var dstCell = dstR * cols + dstC;
            var pushDoneMs = alignMs + pushHoldMs;
            var enterMs = pushDoneMs + stepMs;
            // 推箱完成前脚下必须不被烧死
            if (invulnMs <= enterMs && grid.IsUnsafeMsRange(selfCell, Math.Max(0, invulnMs), enterMs)) continue;
            if (!simGrid.Build(obs, pushFromCell: boxCell, pushToCell: dstCell)) continue;
            var checkFrom = Math.Max(pushDoneMs, invulnMs);
            var endHorizon = Math.Max(enterMs, simGrid.LatestEventMs);
            // 1) 空出的箱位本身在进入后全程安全
            if (!simGrid.IsUnsafeMsRange(boxCell, checkFrom, endHorizon)) {
                var score = 10_000 - enterMs;
                if (score > bestScore) {
                    bestScore = score;
                    bestDir = d;
                }
                continue;
            }
            // 2) 空出的箱位在进入瞬间安全，且能继续迈出一步抵达全程安全的邻格
            if (!simGrid.IsUnsafeMsRange(boxCell, checkFrom, enterMs)) {
                var step2End = Math.Max(enterMs + stepMs, simGrid.LatestEventMs);
                for (int d2 = 0, d2Limit = 4; d2 < d2Limit; d2++) {
                    var nr = boxR + BotSpaceTimeGrid.DirDr[d2];
                    var nc = boxC + BotSpaceTimeGrid.DirDc[d2];
                    if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                    var nCell = nr * cols + nc;
                    if (nCell == selfCell) continue;
                    if (!simGrid.IsPassableAt(nCell, enterMs, canPassBox: false, avoidObstacles: false)) continue;
                    if (!simGrid.IsUnsafeMsRange(nCell, Math.Max(enterMs, invulnMs), step2End)) {
                        var score = 6_000 - enterMs;
                        if (score > bestScore) {
                            bestScore = score;
                            bestDir = d;
                        }
                        break;
                    }
                }
            }
        }
        if ((bestDir >= 0 && bestDir <= 3)) {
            var centerX = selfC * 40;
            var centerY = selfR * 40 + 39;
            if (BotSpaceTimeGrid.DirDc[bestDir] != 0 && selfPosY != centerY) {
                return (selfPosY < centerY ? 3 : 1);
            } else if (BotSpaceTimeGrid.DirDr[bestDir] != 0 && selfPosX != centerX) {
                return (selfPosX < centerX ? 2 : 0);
            }
        }
        return bestDir;
    }

    //
    // 主动推箱规划（非危险期调用）：搜索 0..[MAX_PUSH_STAND_DIST] 步内的安全站位并筛选 Top-K 推箱候选，
    // 借助 `simGrid` 做精确反事实评估，返回是否存在值得执行的推箱计划。
    //
    public bool PlanPushBox(BattleObservationView obs, BotSpaceTimeGrid grid, BotSpaceTimeGrid simGrid, int selfCell, int selfPosX, int selfPosY, long selfSpeedPx, int stepMs, int blockMask, bool hasOpenPathToEnemy, int[] enemyCells, bool[] enemyTrapped, int enemyCount, int[] allyCells, bool[] allyTrapped, int allyCount, int walkCostBefore, bool hasChosenMove) {
        ClearOutput();
        if (obs.SelfCanPassBox || grid.MovableBoxCount == 0) return false;
        var rows = grid.Rows;
        var cols = grid.Cols;
        var cellCount = grid.CellCount;
        if (!(selfCell >= 0 && selfCell < cellCount)) return false;
        EnsureBuffers(cellCount);
        var power = obs.SelfBombPower;
        var fuseMs = Math.Max(((int)(obs.BombFuseMs) - 150), 350);
        var maxEscapeSteps = Math.Clamp(((fuseMs - 250) / Math.Max(stepMs, 100)), 2, 10);
        // 1) 全连通域 BFS（统计当前可达空地数、是否已有安全放泡位、以及边界是否有正在被炸毁的箱子）
        Array.Fill(_baseReachable, false, 0, (cellCount) - (0));
        Array.Fill(_reachDist, -1, 0, (cellCount) - (0));
        Array.Fill(_reachFirstDir, -1, 0, (cellCount) - (0));
        Array.Fill(_reachArriveMs, 0, 0, (cellCount) - (0));
        _baseReachable[selfCell] = true;
        _reachDist[selfCell] = 0;
        var head = 0;
        var tail = 0;
        _bfsQueue[tail++] = selfCell;
        // 1a) 完整空地连通域 BFS（全连通域扫描安全放泡位，避免大开阔半场在 d>6 处误判锁闭）
        var reachBefore = 0;
        var hasBombSiteBefore = false;
        var hasIncomingBoxBreak = false;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            reachBefore++;
            var d = _reachDist[cur];
            if (!hasBombSiteBefore && grid.BombAtCell[cur] < 0 && !grid.IsUnsafeEver(cur)) {
                if (grid.CountNewBoxesHitAt(cur, power) > 0 &&
                                    grid.HasLocalEscapeForBomb(cur, power, maxEscapeSteps, canPassBox: false, avoidObstacles: false)) {
                    hasBombSiteBefore = true;
                }
            }
            var r = cur / cols;
            var c = cur % cols;
            for (int dir = 0, dirLimit = 4; dir < dirLimit; dir++) {
                if (d == 0 && (blockMask & (1 << dir)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[dir];
                var nc = c + BotSpaceTimeGrid.DirDc[dir];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_baseReachable[nCell]) continue;
                if (!grid.IsPassableAt(nCell, 0, canPassBox: false, avoidObstacles: false)) {
                    if (grid.Terrain[nCell] == BotSpaceTimeGrid.TerrainBox &&
                                            grid.BoxDestroyMs[nCell] < BotSpaceTimeGrid.InfTime) {
                        hasIncomingBoxBreak = true;
                    }
                    continue;
                }
                _baseReachable[nCell] = true;
                _reachDist[nCell] = d + 1;
                _bfsQueue[tail++] = nCell;
            }
        }
        var hasUnreachableTrappedAlly = false;
        for (int a = 0, aLimit = allyCount; a < aLimit; a++) {
            if (allyTrapped[a] && !_baseReachable[allyCells[a]]) {
                hasUnreachableTrappedAlly = true;
                break;
            }
        }
        var hasUnreachableTrappedEnemy = false;
        for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
            if (enemyTrapped[e] && !_baseReachable[enemyCells[e]]) {
                hasUnreachableTrappedEnemy = true;
                break;
            }
        }
        // 真正处于锁闭困局：无通敌通路、连通域内无安全放泡点、自身无活跃泡、且连通域边界没有正在被炸开的箱子
        var isBoxedIn = !hasOpenPathToEnemy && !hasBombSiteBefore && obs.SelfActiveBombs == 0 && !hasIncomingBoxBreak;
        var canFallbackBreakout = !hasChosenMove && !hasOpenPathToEnemy && obs.SelfActiveBombs == 0 && !hasIncomingBoxBreak;
        if (!isBoxedIn && !hasUnreachableTrappedAlly && !hasUnreachableTrappedEnemy && !canFallbackBreakout) {
            return false;
        }
        var maxStandDist = ((isBoxedIn ? MaxPushStandDist : (canFallbackBreakout ? 4 : (hasUnreachableTrappedAlly ? 3 : 2))));
        // 1b) 严格全程安全站位 BFS（绝不为了非紧急推箱而跨入炸弹水柱危险格，杜绝安全边界来回抽搐）
        Array.Fill(_reachDist, -1, 0, (cellCount) - (0));
        Array.Fill(_reachFirstDir, -1, 0, (cellCount) - (0));
        Array.Fill(_reachArriveMs, 0, 0, (cellCount) - (0));
        _reachDist[selfCell] = 0;
        head = 0;
        tail = 0;
        _bfsQueue[tail++] = selfCell;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var d = _reachDist[cur];
            if (d >= maxStandDist) continue;
            var r = cur / cols;
            var c = cur % cols;
            var curArrive = _reachArriveMs[cur];
            for (int dir = 0, dirLimit = 4; dir < dirLimit; dir++) {
                if (d == 0 && (blockMask & (1 << dir)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[dir];
                var nc = c + BotSpaceTimeGrid.DirDc[dir];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_reachDist[nCell] >= 0) continue;
                if (!grid.IsPassableAt(nCell, curArrive, canPassBox: false, avoidObstacles: false)) continue;
                if (grid.IsUnsafeEver(nCell)) continue;
                var moveMs = (d == 0 ? BotSpaceTimeGrid.FirstStepTimeMs(selfPosX, selfPosY, nr, nc, selfSpeedPx) : stepMs);
                _reachDist[nCell] = d + 1;
                _reachFirstDir[nCell] = (d == 0 ? dir : _reachFirstDir[cur]);
                _reachArriveMs[nCell] = curArrive + moveMs;
                _bfsQueue[tail++] = nCell;
            }
        }
        // 2) 枚举安全站位旁的可推箱候选，按轻量启发保留 Top-K
        var candCount = 0;
        for (int qIdx = 0, qIdxLimit = tail; qIdx < qIdxLimit; qIdx++) {
            var standCell = _bfsQueue[qIdx];
            var dist = _reachDist[standCell];
            if (dist > maxStandDist) continue;
            if (grid.IsUnsafeEver(standCell)) continue;
            var standR = standCell / cols;
            var standC = standCell % cols;
            for (int dir = 0, dirLimit = 4; dir < dirLimit; dir++) {
                if (dist == 0 && (blockMask & (1 << dir)) != 0) continue;
                var dr = BotSpaceTimeGrid.DirDr[dir];
                var dc = BotSpaceTimeGrid.DirDc[dir];
                var boxR = standR + dr;
                var boxC = standC + dc;
                if (!(boxR >= 0 && boxR < rows)|| !(boxC >= 0 && boxC < cols)) continue;
                var boxCell = boxR * cols + boxC;
                if (!grid.IsMovableBox[boxCell]) continue;
                var dirEnum = BotSpaceTimeGrid.DirEnums[dir];
                var canPushNow = obs.SelfCanPushMovableBox(boxR, boxC, dirEnum);
                var canPushAfterSlide = !canPushNow &&
                                    obs.BoxSlideRemainingMsAt(boxR, boxC) > 0 &&
                                    CanTargetAcceptSlidingBox(obs, boxR, boxC, dirEnum);
                if (!canPushNow && !canPushAfterSlide) continue;
                var dstR = boxR + dr;
                var dstC = boxC + dc;
                if (!(dstR >= 0 && dstR < rows)|| !(dstC >= 0 && dstC < cols)) continue;
                var dstCell = dstR * cols + dstC;
                // 防反向推回死循环
                if (!isBoxedIn && IsRecentReversePush(boxCell, dstCell, obs.NowMs)) continue;
                // 避免随手压毁目标格上的良性地面道具（仅绝境破局允许）
                var crushesGood = IsGoodGroundItemAt(obs, dstR, dstC);
                if (crushesGood && !isBoxedIn) continue;
                // 轻量启发优先级：倾向打开新连通支路 / 把箱子推入当前未连通区 / 靠近自身
                var sideOpen = 0;
                for (int sd = 0, sdLimit = 4; sd < sdLimit; sd++) {
                    var sr = boxR + BotSpaceTimeGrid.DirDr[sd];
                    var sc = boxC + BotSpaceTimeGrid.DirDc[sd];
                    if (!(sr >= 0 && sr < rows)|| !(sc >= 0 && sc < cols)) continue;
                    var sCell = sr * cols + sc;
                    if (sCell == standCell || sCell == dstCell) continue;
                    if (grid.Terrain[sCell] == BotSpaceTimeGrid.TerrainEmpty) sideOpen++;
                }
                var prio = sideOpen * 260 - dist * 95;
                if (!_baseReachable[dstCell]) prio += 320;
                if (canPushAfterSlide) prio -= 120;
                if (crushesGood) prio -= 800;
                if (candCount < TopPushCandidates) {
                    var pos = candCount;
                    while (pos > 0 && prio > _candPrio[pos - 1]) {
                        _candPrio[pos] = _candPrio[pos - 1];
                        _candStand[pos] = _candStand[pos - 1];
                        _candDir[pos] = _candDir[pos - 1];
                        _candBox[pos] = _candBox[pos - 1];
                        _candDst[pos] = _candDst[pos - 1];
                        _candCrushesItem[pos] = _candCrushesItem[pos - 1];
                        pos--;
                    }
                    _candPrio[pos] = prio;
                    _candStand[pos] = standCell;
                    _candDir[pos] = dir;
                    _candBox[pos] = boxCell;
                    _candDst[pos] = dstCell;
                    _candCrushesItem[pos] = crushesGood;
                    candCount++;
                } else if (prio > _candPrio[TopPushCandidates - 1]) {
                    var pos = TopPushCandidates - 1;
                    while (pos > 0 && prio > _candPrio[pos - 1]) {
                        _candPrio[pos] = _candPrio[pos - 1];
                        _candStand[pos] = _candStand[pos - 1];
                        _candDir[pos] = _candDir[pos - 1];
                        _candBox[pos] = _candBox[pos - 1];
                        _candDst[pos] = _candDst[pos - 1];
                        _candCrushesItem[pos] = _candCrushesItem[pos - 1];
                        pos--;
                    }
                    _candPrio[pos] = prio;
                    _candStand[pos] = standCell;
                    _candDir[pos] = dir;
                    _candBox[pos] = boxCell;
                    _candDst[pos] = dstCell;
                    _candCrushesItem[pos] = crushesGood;
                }
            }
        }
        if (candCount == 0) return false;
        // 3) 对 Top-K 推箱候选做精确反事实模拟
        var bestScore = int.MinValue;
        var bestFirstDir = -1;
        var bestStandCell = -1;
        var bestBoxCell = -1;
        var bestDstCell = -1;
        var pushHoldMs = Math.Max((int)(obs.BoxPushHoldMs), 0);
        for (int i = 0, iLimit = candCount; i < iLimit; i++) {
            var standCell = _candStand[i];
            var pushDir = _candDir[i];
            var boxCell = _candBox[i];
            var dstCell = _candDst[i];
            var dist = _reachDist[standCell];
            var arriveMs = _reachArriveMs[standCell];
            var pushDoneMs = arriveMs + pushHoldMs;
            if (!simGrid.Build(obs, pushFromCell: boxCell, pushToCell: dstCell)) continue;
            // 自身安全护栏：推完不得让站位暴露给活跃炸弹，非锁闭困局下也不得把箱子推开后露出带火/待爆的箱位
            if (simGrid.IsUnsafeMsRange(standCell, arriveMs, pushDoneMs)) continue;
            if (simGrid.IsUnsafeEver(standCell)) continue;
            if (!isBoxedIn && simGrid.IsUnsafeEver(boxCell)) continue;
            // 队友安全护栏：不得把队友封死或直接暴露给原本被箱子挡住的炸弹
            var hurtsAlly = false;
            for (int a = 0, aLimit = allyCount; a < aLimit; a++) {
                var aCell = allyCells[a];
                if (!grid.IsUnsafeEver(aCell) && simGrid.IsUnsafeEver(aCell)) {
                    if (allyTrapped[a] || simGrid.CountEscapeDirs(aCell, 0, canPassBox: false, avoidObstacles: false) == 0) {
                        hurtsAlly = true;
                        break;
                    }
                }
                if (!allyTrapped[a] &&
                                    grid.CountEscapeDirs(aCell, 0, canPassBox: false, avoidObstacles: false) > 0 &&
                                    simGrid.CountEscapeDirs(aCell, 0, canPassBox: false, avoidObstacles: false) == 0) {
                    hurtsAlly = true;
                    break;
                }
            }
            if (hurtsAlly) continue;
            // 推箱后的连通域 BFS（单盘 <=195 格，<2us，零分配）
            Array.Fill(_simVisited, false, 0, (cellCount) - (0));
            Array.Fill(_simDist, -1, 0, (cellCount) - (0));
            _simVisited[standCell] = true;
            _simDist[standCell] = 0;
            var sHead = 0;
            var sTail = 0;
            _simQueue[sTail++] = standCell;
            var reachAfter = 0;
            var hasBombSiteAfter = false;
            while (sHead < sTail) {
                var cur = _simQueue[sHead++];
                reachAfter++;
                var sd = _simDist[cur];
                if (!hasBombSiteAfter && sd <= MaxPushStandDist && simGrid.BombAtCell[cur] < 0 && !simGrid.IsUnsafeEver(cur)) {
                    if (simGrid.CountNewBoxesHitAt(cur, power) > 0 &&
                                            simGrid.HasLocalEscapeForBomb(cur, power, maxEscapeSteps, canPassBox: false, avoidObstacles: false)) {
                        hasBombSiteAfter = true;
                    }
                }
                var r = cur / cols;
                var c = cur % cols;
                for (int d = 0, dLimit = 4; d < dLimit; d++) {
                    var nr = r + BotSpaceTimeGrid.DirDr[d];
                    var nc = c + BotSpaceTimeGrid.DirDc[d];
                    if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                    var nCell = nr * cols + nc;
                    if (_simVisited[nCell]) continue;
                    if (!simGrid.IsPassableAt(nCell, pushDoneMs, canPassBox: false, avoidObstacles: false)) continue;
                    _simVisited[nCell] = true;
                    _simDist[nCell] = sd + 1;
                    _simQueue[sTail++] = nCell;
                }
            }
            var reachesEnemyAfter = false;
            var openedTrappedEnemy = false;
            for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
                var eCell = enemyCells[e];
                if (_simVisited[eCell]) {
                    reachesEnemyAfter = true;
                    if (enemyTrapped[e] && !_baseReachable[eCell]) {
                        openedTrappedEnemy = true;
                    }
                }
            }
            var openedTrappedAlly = false;
            for (int a = 0, aLimit = allyCount; a < aLimit; a++) {
                if (allyTrapped[a] && !_baseReachable[allyCells[a]] && _simVisited[allyCells[a]]) {
                    openedTrappedAlly = true;
                    break;
                }
            }
            var reachGain = reachAfter - reachBefore;
            var unlockedBombSite = !hasBombSiteBefore && hasBombSiteAfter;
            var openedEnemyPath = !hasOpenPathToEnemy && reachesEnemyAfter;
            // 仅在真正锁闭破局时计算穿箱 WalkCost 节省量作为破局方向偏置
            var walkSaved = 0;
            if (isBoxedIn && enemyCount > 0 && walkCostBefore < InfWalkCost) {
                var afterCost = ComputeWalkCostAt(simGrid, cols, cellCount, enemyCells, enemyCount, selfCell);
                walkSaved = Math.Max((walkCostBefore - afterCost), 0);
            }
            // 分层准入：严格拒绝常规开荒与战斗期的闲逛推箱，不抢夺正常战术走位
            var score = int.MinValue;
            if (isBoxedIn && (unlockedBombSite || reachGain > 0 || openedEnemyPath || openedTrappedAlly || openedTrappedEnemy)) {
                score = 3_000 +
                                        ((unlockedBombSite ? 2_000 : 0)) +
                                        ((openedEnemyPath ? 1_500 : 0)) +
                                        ((openedTrappedAlly ? 1_200 : 0)) +
                                        ((openedTrappedEnemy ? 1_000 : 0)) +
                                        reachGain * 260 +
                                        walkSaved * 140 -
                                        dist * 120;
            }
            else if (openedTrappedAlly) {
                score = 2_400 + reachGain * 140 - dist * 140;
            }
            else if (openedTrappedEnemy && dist <= 2) {
                score = 2_100 + reachGain * 100 - dist * 140;
            }
            else if (canFallbackBreakout && (unlockedBombSite || reachGain > 0 || openedEnemyPath)) {
                score = 1_500 +
                                        ((unlockedBombSite ? 1_000 : 0)) +
                                        ((openedEnemyPath ? 800 : 0)) +
                                        reachGain * 160 -
                                        dist * 140;
            }
            if (score == int.MinValue) continue;
            if (_candCrushesItem[i]) score -= 1_500;
            var firstDir = (standCell == selfCell ? pushDir : _reachFirstDir[standCell]);
            if (!(firstDir >= 0 && firstDir <= 3)) continue;
            if (score > bestScore) {
                bestScore = score;
                bestFirstDir = firstDir;
                bestStandCell = standCell;
                bestBoxCell = boxCell;
                bestDstCell = dstCell;
            }
        }
        if (!(bestFirstDir >= 0 && bestFirstDir <= 3)) return false;
        // 若站位已在当前格但垂直于推箱方向存在像素偏移，先向本格中心对齐再推箱：
        // 否则在相邻行/列可通行时，BattleSimulation.tryAlignOrNudgeInPlace 会把角色拐角滑回邻格导致高频抽搐。
        var finalFirstDir = bestFirstDir;
        if (bestStandCell == selfCell) {
            var selfR = selfCell / cols;
            var selfC = selfCell % cols;
            var centerX = selfC * 40;
            var centerY = selfR * 40 + 39;
            if (BotSpaceTimeGrid.DirDc[bestFirstDir] != 0 && selfPosY != centerY) {
                finalFirstDir = (selfPosY < centerY ? 3 : 1); // DOWN / UP 回到本格中心
            } else if (BotSpaceTimeGrid.DirDr[bestFirstDir] != 0 && selfPosX != centerX) {
                finalFirstDir = (selfPosX < centerX ? 2 : 0); // RIGHT / LEFT 回到本格中心
            }
        }
        OutFirstDir = finalFirstDir;
        OutScore = bestScore;
        OutIsMustBreakout = isBoxedIn;
        OutIsImmediatePush = bestStandCell == selfCell && finalFirstDir == bestFirstDir;
        if (OutIsImmediatePush) {
            _lastPushFromCell = bestBoxCell;
            _lastPushDstCell = bestDstCell;
            _lastPushAtMs = obs.NowMs;
        }
        return true;
    }

    private bool IsRecentReversePush(int boxCell, int dstCell, long nowMs) {
        if (_lastPushFromCell < 0 || _lastPushDstCell < 0) return false;
        if (nowMs - _lastPushAtMs > AntiUndoMs) return false;
        return boxCell == _lastPushDstCell && dstCell == _lastPushFromCell;
    }

    private bool IsGoodGroundItemAt(BattleObservationView obs, int row, int col) {
        if (obs.SelfCannotEatItem || !obs.HasItemAt(row, col)) return false;
        var cat = obs.ItemCategoryAt(row, col);
        if (cat is null) return false;
        return cat != BattleItemCategory.Other && cat != BattleItemCategory.Lucci;
    }

    private bool CanTargetAcceptSlidingBox(BattleObservationView obs, int boxRow, int boxCol, BotMoveDirection dir) {
        var toRow = boxRow + dir.Dy;
        var toCol = boxCol + dir.Dx;
        if (!obs.InBounds(toRow, toCol) || !obs.TileKindAt(toRow, toCol).Walkable()) return false;
        if (obs.HasBombAt(toRow, toCol) || obs.HasObstacleAt(toRow, toCol)) return false;
        var itemType = obs.ItemTypeAt(toRow, toCol);
        if (itemType == 138 || itemType == 139) return false;
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (!obs.SlotHasSeat(s) || !obs.SlotIsAlive(s)) continue;
            if (obs.SlotGridRow(s) == toRow && obs.SlotGridCol(s) == toCol) return false;
        }
        return true;
    }

    private int ComputeWalkCostAt(BotSpaceTimeGrid g, int cols, int cellCount, int[] enemyCells, int enemyCount, int targetCell) {
        Array.Fill(_simWalkCost, InfWalkCost, 0, (cellCount) - (0));
        Array.Fill(_simWalkVisited, false, 0, (cellCount) - (0));
        for (int i = 0, iLimit = enemyCount; i < iLimit; i++) {
            _simWalkCost[enemyCells[i]] = 0;
        }
        var rows = g.Rows;
        for (int iter = 0, iterLimit = cellCount; iter < iterLimit; iter++) {
            var u = -1;
            var best = InfWalkCost;
            for (int cValue = 0, cValueLimit = cellCount; cValue < cValueLimit; cValue++) {
                if (!_simWalkVisited[cValue] && _simWalkCost[cValue] < best) {
                    best = _simWalkCost[cValue];
                    u = cValue;
                }
            }
            if (u < 0) break;
            if (u == targetCell) return best;
            _simWalkVisited[u] = true;
            var stepCost = (g.Terrain[u] == BotSpaceTimeGrid.TerrainBox &&
                            g.BoxDestroyMs[u] == BotSpaceTimeGrid.InfTime ? 4 : 1);
            var r = u / cols;
            var c = u % cols;
            var cand = best + stepCost;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var v = nr * cols + nc;
                if (!BotSpaceTimeGrid.BlocksMove(g.Terrain[v]) && cand < _simWalkCost[v]) {
                    _simWalkCost[v] = cand;
                }
            }
        }
        return _simWalkCost[targetCell];
    }

    private const int MaxPushStandDist = 6;

    private const int TopPushCandidates = 6;

    private const long AntiUndoMs = 3_000L;

    private const int InfWalkCost = 1000;
}
