// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BotActiveItemPlanner.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 零堆分配、线程隔离的主动道具战术规划器（每个 [BasicBotBrain] / [TacticalBotBrain] 实例独享）。
//
// 首期覆盖四大主动道具的完整决策闭环：
// 1. **针（Needle）**：受困时在脚下火焰熄灭后立刻自救脱困（近敌补刀/爆泡临界时立即抢救；安全且队友紧贴时省针）；
// 2. **盾牌（Shield）**：时空逃生无解或脚下即爆无法撤离时精准开盾抗伤，避免闲逛期浪费；
// 3. **弹簧鞋（Spring）**：
// - 绝境逃生：常规逃生无解时跳过紧邻水泡/箱子/铁丝网/墙体落入安全格；
// - 跨铁丝网/障碍破局（Camp 等分隔图核心路径）：全连通域安全寻路至最优起跳格，跨越铁丝网切入敌方半场或直达不可达受困目标；
// 4. **飞镖（Dart）**：沿四向射线追踪可穿透铁丝网的首个活跃水泡，经 [BotSpaceTimeGrid] 反事实模拟确认不伤己不坑友且能提前瞬爆命中敌人时果断发射。
//
internal sealed class BotActiveItemPlanner {
    public BotActiveItemPlanner() {
        _bufCells = 0;
        _reachDist = new int[0];
        _reachFirstDir = new int[0];
        _reachArriveMs = new int[0];
        _baseReachable = new bool[0];
        _enemySideVisited = new bool[0];
        _enemyOpenVisited = new bool[0];
        _bfsQueue = new int[0];
        OutImmediateSpring = false;
        OutDir = -1;
        OutScore = int.MinValue;
    }

    private int _bufCells;

    private int[] _reachDist;

    private int[] _reachFirstDir;

    private int[] _reachArriveMs;

    private bool[] _baseReachable;

    private bool[] _enemySideVisited;

    private bool[] _enemyOpenVisited;

    private int[] _bfsQueue;

    // 战略弹簧规划零装箱输出槽。
    public bool OutImmediateSpring { get; private set; }

    public int OutDir { get; private set; }

    public int OutScore { get; private set; }

    public void Reset() {
        ClearOutput();
    }

    private void ClearOutput() {
        OutImmediateSpring = false;
        OutDir = -1;
        OutScore = int.MinValue;
    }

    private void EnsureBuffers(int cellCount) {
        if (_bufCells >= cellCount) return;
        _bufCells = cellCount;
        _reachDist = new int[cellCount];
        _reachFirstDir = new int[cellCount];
        _reachArriveMs = new int[cellCount];
        _baseReachable = new bool[cellCount];
        _enemySideVisited = new bool[cellCount];
        _enemyOpenVisited = new bool[cellCount];
        _bfsQueue = new int[cellCount];
    }

    // ========================================================================
    // 1. 自救针（Needle）
    // ========================================================================
    public bool ShouldUseNeedle(BattleObservationView obs) {
        if (!obs.SelfCanUseNeedleNow) return false;
        var selfSlot = obs.SelfSlotId;
        var selfTeam = obs.SelfTeamId;
        var sr = obs.SelfGridRow;
        var sc = obs.SelfGridCol;
        var remTrappedMs = obs.SelfTrappedRemainingMs;
        var minEnemyManh = int.MaxValue;
        var minAllyManh = int.MaxValue;
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (s == selfSlot || !obs.SlotHasSeat(s) || !obs.SlotIsAlive(s) || obs.SlotIsTrapped(s)) continue;
            var manh = Math.Abs(obs.SlotGridRow(s) - sr) + Math.Abs(obs.SlotGridCol(s) - sc);
            if (obs.SlotTeamId(s) == selfTeam) {
                if (manh < minAllyManh) minAllyManh = manh;
            } else {
                if (manh < minEnemyManh) minEnemyManh = manh;
            }
        }
        // 敌人在近身补刀距离内，或爆泡倒计时临界：立刻扎针抢活
        if (minEnemyManh <= 2 || ((remTrappedMs >= 1L && remTrappedMs <= NeedlePanicMs))) {
            return true;
        }
        // 若脚下火焰仍在燃烧，等火焰熄灭再脱泡，避免同帧二次进泡白交针
        if (obs.FlameRemainingMsAt(sr, sc) > 0) {
            return false;
        }
        // 周围安全且紧邻队友 1 格内可救、且时间充裕时暂缓省针
        if (minAllyManh <= 1 && minEnemyManh > 3 && (remTrappedMs == 0L || remTrappedMs > NeedleAllyWaitMs)) {
            return false;
        }
        return true;
    }

    // ========================================================================
    // 2. 盾牌（Shield）
    // ========================================================================
    public bool ShouldActivateShield(BattleObservationView obs, BotSpaceTimeGrid grid, int selfCell, bool selfDangerNow, bool baseFound, int chosenDir, int selfPosX, int selfPosY, long selfSpeedPx) {
        if (!obs.SelfCanUseShieldNow) return false;
        if (!selfDangerNow) return false;
        if (obs.SelfInvulnRemainingMs >= ShieldExistingInvulnSkipMs) return false;
        var rows = grid.Rows;
        var cols = grid.Cols;
        var r = selfCell / cols;
        var c = selfCell % cols;
        var dangerHere = obs.DangerAt(r, c);
        if (dangerHere < 0) return false;
        // 1) 脚下已着火或 0..400ms 即爆且常规逃生无解 / 来不及跨出本格
        if (!baseFound && dangerHere <= ShieldNoEscapeTriggerMs) {
            return true;
        }
        if (dangerHere <= ShieldImminentTriggerMs) {
            if (!(chosenDir >= 0 && chosenDir <= 3)) return true;
            var nr = r + BotSpaceTimeGrid.DirDr[chosenDir];
            var nc = c + BotSpaceTimeGrid.DirDc[chosenDir];
            if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) return true;
            var stepMs = BotSpaceTimeGrid.FirstStepTimeMs(selfPosX, selfPosY, nr, nc, selfSpeedPx);
            var nextDanger = obs.DangerAt(nr, nc);
            if (stepMs + 40 > dangerHere || (nextDanger >= 0 && nextDanger <= ShieldImminentTriggerMs)) {
                return true;
            }
        }
        return false;
    }

    // ========================================================================
    // 3. 弹簧鞋（Spring）—— 绝境跳逃 + 跨铁丝网/障碍战略突破
    // ========================================================================
    //
    // 绝境弹簧逃生：常规时空逃生无解时，检查四向能否立刻跳过水泡/箱子/铁丝网/墙体落入安全格。
    // @return 建议起跳方向 `0..3`，无解返回 `-1`。
    //
    public int PlanEmergencySpringDir(BattleObservationView obs, BotSpaceTimeGrid grid, int selfCell, int invulnBuckets) {
        if (obs.SelfActiveItemKind != ActiveItemKind.Spring || obs.SelfActiveItemCount <= 0) return -1;
        if (obs.SelfIsRiding || obs.SelfIsTrapped || obs.SelfIsSpringJumping || obs.SelfRideAnimLockRemainingMs > 0L) {
            return -1;
        }
        var rows = grid.Rows;
        var cols = grid.Cols;
        var selfR = selfCell / cols;
        var selfC = selfCell % cols;
        var latestBucket = Math.Min(((grid.LatestEventMs + 99) / BotSpaceTimeGrid.BucketMs), BotSpaceTimeGrid.MaxBucketIndex);
        var bestDir = -1;
        var bestScore = int.MinValue;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dirEnum = BotSpaceTimeGrid.DirEnums[d];
            var jc = obs.SelfCanSpringJump(dirEnum);
            if (jc <= 0) continue;
            var dstR = selfR + BotSpaceTimeGrid.DirDr[d] * (jc + 1);
            var dstC = selfC + BotSpaceTimeGrid.DirDc[d] * (jc + 1);
            if (!(dstR >= 0 && dstR < rows)|| !(dstC >= 0 && dstC < cols)) continue;
            var landCell = dstR * cols + dstC;
            var jumpMs = EstimateJumpDurationMs(obs.SelfPosX, obs.SelfPosY, dstR, dstC, d);
            var landBucket = Math.Clamp(((jumpMs + 99) / BotSpaceTimeGrid.BucketMs), 0, BotSpaceTimeGrid.MaxBucketIndex);
            var checkFrom = Math.Max(landBucket, invulnBuckets);
            var checkEnd = Math.Min(Math.Max(latestBucket, landBucket), BotSpaceTimeGrid.MaxBucketIndex);
            // 落地瞬间脚下不能直接着火
            if (checkFrom <= landBucket && grid.IsUnsafeBucketRange(landCell, checkFrom, landBucket)) continue;
            var safeForever = checkFrom > checkEnd || !grid.IsUnsafeBucketRange(landCell, checkFrom, checkEnd);
            var escapeDirs = grid.CountEscapeDirs(landCell, landBucket, canPassBox: false, avoidObstacles: false);
            if (!safeForever && escapeDirs == 0) continue;
            var score = ((safeForever ? 10_000 : 5_000)) + escapeDirs * 180 - jc * 200;
            if (score > bestScore) {
                bestScore = score;
                bestDir = d;
            }
        }
        return bestDir;
    }

    //
    // 战略弹簧鞋跨越规划（核心解决 Camp 铁丝网隔断两队及封闭隔离区突破）：
    // - 当当前区域无法通敌（尤其是被铁丝网/墙体隔断）或存在不可达受困队友/敌人时，
    // 在当前安全连通域内搜索所有合法起跳点，选择最能切入敌方半场或直达目标的跳跃计划。
    //
    public bool PlanStrategicSpringCrossing(BattleObservationView obs, BotSpaceTimeGrid grid, int selfCell, int selfPosX, int selfPosY, long selfSpeedPx, int stepMs, int blockMask, int[] enemyCells, bool[] enemyTrapped, int enemyCount, int[] allyCells, bool[] allyTrapped, int allyCount, bool[]? avoidCells = null) {
        ClearOutput();
        if (obs.SelfActiveItemKind != ActiveItemKind.Spring || obs.SelfActiveItemCount <= 0) return false;
        if (obs.SelfIsRiding || obs.SelfIsTrapped || obs.SelfIsSpringJumping || obs.SelfRideAnimLockRemainingMs > 0L) {
            return false;
        }
        var rows = grid.Rows;
        var cols = grid.Cols;
        var cellCount = grid.CellCount;
        if (!(selfCell >= 0 && selfCell < cellCount)) return false;
        EnsureBuffers(cellCount);
        // 1) 从敌方出发做两次 BFS：
        //    - enemySideVisited：穿透空地与可炸箱子（不穿墙与铁丝网），标出“敌方所在物理半场”；
        //    - enemyOpenVisited：仅穿空地，标出“当前开阔直达敌人的连通域”。
        Array.Fill(_enemySideVisited, false, 0, (cellCount) - (0));
        Array.Fill(_enemyOpenVisited, false, 0, (cellCount) - (0));
        var head = 0;
        var tail = 0;
        for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
            var ec = enemyCells[e];
            if ((ec >= 0 && ec < cellCount)&& !_enemySideVisited[ec]) {
                _enemySideVisited[ec] = true;
                _bfsQueue[tail++] = ec;
            }
        }
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_enemySideVisited[nCell]) continue;
                if (BotSpaceTimeGrid.BlocksMove(grid.Terrain[nCell])) continue;
                _enemySideVisited[nCell] = true;
                _bfsQueue[tail++] = nCell;
            }
        }
        head = 0;
        tail = 0;
        for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
            var ec = enemyCells[e];
            if ((ec >= 0 && ec < cellCount)&& !_enemyOpenVisited[ec]) {
                _enemyOpenVisited[ec] = true;
                _bfsQueue[tail++] = ec;
            }
        }
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var r = cur / cols;
            var c = cur % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var nr = r + BotSpaceTimeGrid.DirDr[d];
                var nc = c + BotSpaceTimeGrid.DirDc[d];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_enemyOpenVisited[nCell]) continue;
                if (grid.Terrain[nCell] != BotSpaceTimeGrid.TerrainEmpty) continue;
                _enemyOpenVisited[nCell] = true;
                _bfsQueue[tail++] = nCell;
            }
        }
        // 2) 从自身出发做完整当前连通域 BFS，并记录全程安全起跳站位
        Array.Fill(_baseReachable, false, 0, (cellCount) - (0));
        Array.Fill(_reachDist, -1, 0, (cellCount) - (0));
        Array.Fill(_reachFirstDir, -1, 0, (cellCount) - (0));
        Array.Fill(_reachArriveMs, 0, 0, (cellCount) - (0));
        _baseReachable[selfCell] = true;
        _reachDist[selfCell] = 0;
        head = 0;
        tail = 0;
        _bfsQueue[tail++] = selfCell;
        while (head < tail) {
            var cur = _bfsQueue[head++];
            var d = _reachDist[cur];
            var curArrive = _reachArriveMs[cur];
            var r = cur / cols;
            var c = cur % cols;
            for (int dir = 0, dirLimit = 4; dir < dirLimit; dir++) {
                if (d == 0 && (blockMask & (1 << dir)) != 0) continue;
                var nr = r + BotSpaceTimeGrid.DirDr[dir];
                var nc = c + BotSpaceTimeGrid.DirDc[dir];
                if (!(nr >= 0 && nr < rows)|| !(nc >= 0 && nc < cols)) continue;
                var nCell = nr * cols + nc;
                if (_baseReachable[nCell]) continue;
                if (!grid.IsPassableAt(nCell, curArrive, canPassBox: false, avoidObstacles: false)) continue;
                _baseReachable[nCell] = true;
                if (!grid.IsUnsafeEver(nCell) && (avoidCells == null || !avoidCells[nCell])) {
                    var moveMs = (d == 0 ? BotSpaceTimeGrid.FirstStepTimeMs(selfPosX, selfPosY, nr, nc, selfSpeedPx) : stepMs);
                    _reachDist[nCell] = d + 1;
                    _reachFirstDir[nCell] = (d == 0 ? dir : _reachFirstDir[cur]);
                    _reachArriveMs[nCell] = curArrive + moveMs;
                    _bfsQueue[tail++] = nCell;
                }
            }
        }
        var separatedByBarrier = enemyCount > 0 && !_enemySideVisited[selfCell];
        var openPathBlocked = enemyCount > 0 && !_enemyOpenVisited[selfCell];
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
        // 仅在被铁丝网/墙体隔离、或开阔通道受阻、或需要越障救队友/补刀时触发战略跳跃
        if (!separatedByBarrier && !openPathBlocked && !hasUnreachableTrappedAlly && !hasUnreachableTrappedEnemy) {
            return false;
        }
        var charges = obs.SelfActiveItemCount;
        var bestScore = int.MinValue;
        var bestStandCell = -1;
        var bestJumpDir = -1;
        for (int qIdx = 0, qIdxLimit = tail; qIdx < qIdxLimit; qIdx++) {
            var standCell = _bfsQueue[qIdx];
            var dist = _reachDist[standCell];
            if (dist < 0 || grid.IsUnsafeEver(standCell)) continue;
            var standR = standCell / cols;
            var standC = standCell % cols;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var dirEnum = BotSpaceTimeGrid.DirEnums[d];
                var jc = obs.ComputeSpringJumpCount(standR, standC, dirEnum, charges);
                if (jc <= 0) continue;
                var dr = BotSpaceTimeGrid.DirDr[d];
                var dc = BotSpaceTimeGrid.DirDc[d];
                var landR = standR + dr * (jc + 1);
                var landC = standC + dc * (jc + 1);
                if (!(landR >= 0 && landR < rows)|| !(landC >= 0 && landC < cols)) continue;
                var landCell = landR * cols + landC;
                // 落点必须全程安全且无活跃火焰
                if (grid.IsUnsafeEver(landCell) || grid.CellFlameRemMs[landCell] > 0) continue;
                // 不要跳进一个 0 出路的死坑（除非能立刻救队友或补刀）
                var landEscapes = grid.CountEscapeDirs(landCell, 0, canPassBox: false, avoidObstacles: false);
                var crossedBarbedWire = false;
                for (int step = 1, stepLimit = jc; step <= stepLimit; step++) {
                    var midCell = (standR + dr * step) * cols + (standC + dc * step);
                    if (grid.Terrain[midCell] == BotSpaceTimeGrid.TerrainBarbedWire) {
                        crossedBarbedWire = true;
                        break;
                    }
                }
                // 检查落点是否直接贴近不可达的受困队友/敌人
                var rescuesTrappedAlly = false;
                for (int a = 0, aLimit = allyCount; a < aLimit; a++) {
                    if (allyTrapped[a] && !_baseReachable[allyCells[a]]) {
                        var ar = allyCells[a] / cols;
                        var ac = allyCells[a] % cols;
                        if (Math.Abs(ar - landR) + Math.Abs(ac - landC) <= 2) {
                            rescuesTrappedAlly = true;
                            break;
                        }
                    }
                }
                var reachesTrappedEnemy = false;
                for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
                    if (enemyTrapped[e] && !_baseReachable[enemyCells[e]]) {
                        var er = enemyCells[e] / cols;
                        var ec = enemyCells[e] % cols;
                        if (Math.Abs(er - landR) + Math.Abs(ec - landC) <= 2) {
                            reachesTrappedEnemy = true;
                            break;
                        }
                    }
                }
                var entersEnemySide = separatedByBarrier && _enemySideVisited[landCell];
                var entersEnemyOpen = openPathBlocked && _enemyOpenVisited[landCell];
                var entersNewComponent = !_baseReachable[landCell];
                if (!entersEnemySide && !entersEnemyOpen && !rescuesTrappedAlly && !reachesTrappedEnemy &&
                                    !(crossedBarbedWire && entersNewComponent)) {
                    continue;
                }
                if (landEscapes == 0 && !rescuesTrappedAlly && !reachesTrappedEnemy && !entersEnemySide) {
                    continue;
                }
                var minEnemyManh = 30;
                for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
                    var er = enemyCells[e] / cols;
                    var ec = enemyCells[e] % cols;
                    var m = Math.Abs(er - landR) + Math.Abs(ec - landC);
                    if (m < minEnemyManh) minEnemyManh = m;
                }
                var score = 0;
                if (entersEnemySide) score += 6_000;
                if (entersEnemyOpen) score += 2_200;
                if (rescuesTrappedAlly) score += 5_500;
                if (reachesTrappedEnemy) score += 4_200;
                if (crossedBarbedWire && entersNewComponent) score += 3_600;
                score += landEscapes * 120;
                score -= dist * 130;
                score -= jc * 180;
                score -= minEnemyManh * 35;
                if (score > bestScore) {
                    bestScore = score;
                    bestStandCell = standCell;
                    bestJumpDir = d;
                }
            }
        }
        if (bestStandCell < 0 || !(bestJumpDir >= 0 && bestJumpDir <= 3)) return false;
        if (bestStandCell == selfCell) {
            OutImmediateSpring = true;
            OutDir = bestJumpDir;
            OutScore = bestScore;
            return true;
        }
        var firstDir = _reachFirstDir[bestStandCell];
        if (!(firstDir >= 0 && firstDir <= 3)) return false;
        OutImmediateSpring = false;
        OutDir = firstDir;
        OutScore = bestScore;
        return true;
    }

    // ========================================================================
    // 4. 飞镖（Dart）—— 远程狙爆敌人 / 精准反事实连锁校验
    // ========================================================================
    //
    // 扫描当前格四向射线上的首个活跃水泡，经 `simGrid` 反事实模拟验证：
    // - 不伤及自身且不坑队友；
    // - 飞镖提前引爆（含连锁）能覆盖至少一名未受困敌人当前所在格（且较自然引爆显著提速，形成突袭瞬爆）。
    //
    // @return 建议发射方向 `0..3`，无可射目标返回 `-1`。
    //
    public int PlanDartShotDir(BattleObservationView obs, BotSpaceTimeGrid grid, BotSpaceTimeGrid simGrid, int selfCell, int invulnBuckets, int[] enemyCells, bool[] enemyTrapped, int enemyCount, int[] allyCells, bool[] allyTrapped, int allyCount) {
        if (!obs.SelfCanUseDartNow || obs.BombCount <= 0 || enemyCount <= 0) return -1;
        var rows = grid.Rows;
        var cols = grid.Cols;
        var selfR = selfCell / cols;
        var selfC = selfCell % cols;
        var flameMs = Math.Clamp((int)(obs.FlameWindowMs), 100, 1_500);
        var invulnMs = invulnBuckets * BotSpaceTimeGrid.BucketMs;
        var bestDir = -1;
        var bestScore = int.MinValue;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dr = BotSpaceTimeGrid.DirDr[d];
            var dc = BotSpaceTimeGrid.DirDc[d];
            var r = selfR;
            var c = selfC;
            var steps = 0;
            var hitBombGridIdx = -1;
            while (true) {
                r += dr;
                c += dc;
                steps++;
                if (!(r >= 0 && r < rows)|| !(c >= 0 && c < cols)) break;
                var cell = r * cols + c;
                var bIdx = grid.BombAtCell[cell];
                if (bIdx >= 0) {
                    hitBombGridIdx = bIdx;
                    break;
                }
                var t = grid.Terrain[cell];
                // 墙与箱子挡住飞镖；铁丝网 (TERRAIN_BARBED_WIRE) 允许飞镖穿透
                if (t == BotSpaceTimeGrid.TerrainWall || t == BotSpaceTimeGrid.TerrainBox) break;
            }
            if (hitBombGridIdx < 0) continue;
            // 从 obs 查出该水泡的真实 bombId 与剩余引信
            var targetCell = grid.BombCell[hitBombGridIdx];
            var targetRow = targetCell / cols;
            var targetCol = targetCell % cols;
            var targetBombId = -1;
            var origRemMs = int.MaxValue;
            for (int bi = 0, biLimit = obs.BombCount; bi < biLimit; bi++) {
                if (obs.BombRowAt(bi) == targetRow && obs.BombColAt(bi) == targetCol) {
                    targetBombId = obs.BombIdAt(bi);
                    origRemMs = (int)(Math.Min(obs.BombRemainingMsAt(bi), (long)(int.MaxValue)));
                    break;
                }
            }
            if (targetBombId < 0) continue;
            var rangePx = steps * 40;
            var delayMs = Math.Max((1200 * rangePx / 1000), 0);
            // 水泡原本就要立刻自爆时无需浪费飞镖
            if (origRemMs <= delayMs + DartMinAdvanceMs) continue;
            if (!simGrid.Build(obs, detonateBombId: targetBombId, detonateAtMs: delayMs)) continue;
            // 1) 严格自身安全护栏：引爆后不能炸到自己
            var checkEndMs = delayMs + flameMs;
            if (invulnMs <= checkEndMs && simGrid.IsUnsafeMsRange(selfCell, Math.Max(0, invulnMs), checkEndMs)) {
                continue;
            }
            // 2) 严格队友安全护栏：不能把队友拖入提前火焰
            var hurtsAlly = false;
            for (int a = 0, aLimit = allyCount; a < aLimit; a++) {
                var aCell = allyCells[a];
                if (simGrid.IsUnsafeMsRange(aCell, delayMs, checkEndMs)) {
                    if (allyTrapped[a] || !grid.IsUnsafeMsRange(aCell, delayMs, checkEndMs)) {
                        hurtsAlly = true;
                        break;
                    }
                }
            }
            if (hurtsAlly) continue;
            // 3) 评估对未受困敌人的瞬爆命中收益
            var hitEnemies = 0;
            var bonus = 0;
            for (int e = 0, eLimit = enemyCount; e < eLimit; e++) {
                if (enemyTrapped[e]) continue;
                var eCell = enemyCells[e];
                // 命中窗口覆盖敌人当前格（水柱在 delayMs 爆发，持续 flameMs）
                if (simGrid.IsUnsafeMsRange(eCell, delayMs, delayMs + 150)) {
                    hitEnemies++;
                    var eEscapes = simGrid.CountEscapeDirs(eCell, delayMs / BotSpaceTimeGrid.BucketMs, false, false);
                    if (eEscapes <= 2) bonus += 500;
                    if (delayMs <= 350) bonus += 400;
                }
            }
            if (hitEnemies == 0) continue;
            var score = hitEnemies * 2_000 + bonus - delayMs;
            if (score > bestScore) {
                bestScore = score;
                bestDir = d;
            }
        }
        return bestDir;
    }

    private int EstimateJumpDurationMs(int fromX, int fromY, int dstRow, int dstCol, int dirIdx) {
        var dstX = dstCol * 40;
        var dstY = dstRow * 40 + 39;
        var distPx = Math.Max(Math.Abs(dstX - fromX), Math.Abs(dstY - fromY));
        var baseTicks = Math.Max(((distPx + 6) / 7), 1);
        var totalTicks = (dirIdx == 1 ? baseTicks + 2 : baseTicks);
        return totalTicks * 30;
    }

    private const long NeedlePanicMs = 1_500L;

    private const long NeedleAllyWaitMs = 2_500L;

    private const int ShieldNoEscapeTriggerMs = 700;

    private const int ShieldImminentTriggerMs = 350;

    private const long ShieldExistingInvulnSkipMs = 450L;

    private const int DartMinAdvanceMs = 300;
}
