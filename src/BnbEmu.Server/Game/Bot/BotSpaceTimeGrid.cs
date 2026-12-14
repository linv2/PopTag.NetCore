// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BotSpaceTimeGrid.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 零堆分配、线程隔离的泡泡堂时空危险图引擎（每 Bot 实例独享复用数组）。
//
// - 支持任意 `rows × cols` 棋盘尺寸；
// - 支持多耐久箱子（`tileHpAt`）、滑行水泡续命引信（`bombIsMovingAt` / `bombLandingFuseMsAt`）、
// 精确火焰剩余窗口（`flameRemainingMsAt`）与真实 `flameWindowMs`；
// - 支持按需注入 1~2 颗假想水泡做反事实前瞻（单泡验证 / 二连泡封杀验证）；
// - 使用 64-bit 位掩码与安全格 fast-path 构建 82 桶前缀和，单次区间安全查询 O(1)。
//
internal sealed class BotSpaceTimeGrid {
    public BotSpaceTimeGrid() {
        Rows = 0;
        Cols = 0;
        CellCount = 0;
        BombCount = 0;
        LatestEventMs = 0;
        Terrain = new byte[0];
        IsMovableBox = new bool[0];
        MovableBoxCount = 0;
        HasObstacle = new bool[0];
        IsPinTile = new bool[0];
        CellFlameRemMs = new int[0];
        BoxDestroyMs = new int[0];
        BombAtCell = new int[0];
        CellBombMask = new long[0];
        DangerPrefix = new byte[0];
        BombCell = new int[MaxBombs];
        BombPower = new int[MaxBombs];
        BombOwner = new int[MaxBombs];
        BombExplodeMs = new int[MaxBombs];
        BombFlameEndMs = new int[MaxBombs];
        _bombProcessed = new bool[MaxBombs];
        SimBoxHp = new int[0];
    }

    public int Rows { get; private set; }

    public int Cols { get; private set; }

    public int CellCount { get; private set; }

    public int BombCount { get; private set; }

    public int LatestEventMs { get; private set; }

    public byte[] Terrain { get; private set; }

    public bool[] IsMovableBox { get; private set; }

    public int MovableBoxCount { get; private set; }

    public bool[] HasObstacle { get; private set; }

    public bool[] IsPinTile { get; private set; }

    public int[] CellFlameRemMs { get; private set; }

    public int[] BoxDestroyMs { get; private set; }

    public int[] BombAtCell { get; private set; }

    public long[] CellBombMask { get; private set; }

    public byte[] DangerPrefix { get; private set; }

    public int[] BombCell { get; }

    public int[] BombPower { get; }

    public int[] BombOwner { get; }

    public int[] BombExplodeMs { get; }

    public int[] BombFlameEndMs { get; }

    private readonly bool[] _bombProcessed;

    // 本次模拟结束后各格箱子的剩余耐久（可用于感知多耐久箱受击进展）。
    public int[] SimBoxHp { get; private set; }

    public void EnsureSize(int rows, int cols) {
        var count = rows * cols;
        this.Rows = rows;
        this.Cols = cols;
        this.CellCount = count;
        if (Terrain.Length < count) {
            Terrain = new byte[count];
            IsMovableBox = new bool[count];
            HasObstacle = new bool[count];
            IsPinTile = new bool[count];
            CellFlameRemMs = new int[count];
            BoxDestroyMs = new int[count];
            BombAtCell = new int[count];
            CellBombMask = new long[count];
            DangerPrefix = new byte[count * Buckets];
            SimBoxHp = new int[count];
        }
    }

    public int CellIndex(int row, int col) => row * Cols + col;

    public int RowOf(int cell) => cell / Cols;

    public int ColOf(int cell) => cell % Cols;

    //
    // 基于当前观测构建时空危险图；可选追加 1~2 颗假想水泡或 1 次假想推箱位移（`pushFromCell -> pushToCell`）用于反事实前瞻。
    //
    // @return 若假想泡或假想推箱位置非法，返回 `false`。
    //
    public bool Build(BattleObservationView obs, int extraCell1 = -1, int extraPower1 = 1, int extraFuseMs1 = 0, int extraOwner1 = -1, int extraCell2 = -1, int extraPower2 = 1, int extraFuseMs2 = 0, int extraOwner2 = -1, int pushFromCell = -1, int pushToCell = -1, int detonateBombId = -1, int detonateAtMs = 0) {
        var rCount = obs.BoardRows;
        var cCount = obs.BoardCols;
        if (rCount <= 0 || cCount <= 0) return false;
        EnsureSize(rCount, cCount);
        var maxEvent = 0;
        var mBoxCount = 0;
        var idx = 0;
        for (int r = 0, rLimit = rCount; r < rLimit; r++) {
            for (int c = 0, cLimit = cCount; c < cLimit; c++) {
                var kind = obs.TileKindAt(r, c);
                Terrain[idx] = ((kind == TileKind.Wall ? TerrainWall : (kind == TileKind.BarbedWire ? TerrainBarbedWire : (kind.Destructible() ? TerrainBox : TerrainEmpty))));
                var movable = kind == TileKind.MovableBox;
                IsMovableBox[idx] = movable;
                if (movable) mBoxCount++;
                SimBoxHp[idx] = (kind.Destructible() ? Math.Max(obs.TileHpAt(r, c), 1) : 0);
                HasObstacle[idx] = obs.HasObstacleAt(r, c);
                IsPinTile[idx] = obs.IsPinTileAt(r, c);
                var fRem = Math.Clamp(obs.FlameRemainingMsAt(r, c), 0, MaxHorizonMs);
                CellFlameRemMs[idx] = fRem;
                if (fRem > maxEvent) maxEvent = fRem;
                BoxDestroyMs[idx] = InfTime;
                BombAtCell[idx] = -1;
                CellBombMask[idx] = 0L;
                idx++;
            }
        }
        MovableBoxCount = mBoxCount;
        // 0) 可选假想推箱位移（在水柱传播之前生效，自动反映箱子位移对火焰阻断与通路的影响）
        if (pushFromCell >= 0 || pushToCell >= 0) {
            if (!(pushFromCell >= 0 && pushFromCell < CellCount)|| !(pushToCell >= 0 && pushToCell < CellCount)|| pushFromCell == pushToCell) {
                return false;
            }
            if (!IsMovableBox[pushFromCell] || Terrain[pushToCell] != TerrainEmpty) {
                return false;
            }
            var movedHp = Math.Max(SimBoxHp[pushFromCell], 1);
            Terrain[pushFromCell] = TerrainEmpty;
            IsMovableBox[pushFromCell] = false;
            SimBoxHp[pushFromCell] = 0;
            Terrain[pushToCell] = TerrainBox;
            IsMovableBox[pushToCell] = true;
            SimBoxHp[pushToCell] = movedHp;
        }
        // 1) 装载场上真实活跃水泡
        var n = 0;
        var realBombs = obs.BombCount;
        for (int i = 0, iLimit = realBombs; i < iLimit; i++) {
            if (n >= MaxBombs) break;
            var br = obs.BombRowAt(i);
            var bc = obs.BombColAt(i);
            if (!(br >= 0 && br < rCount)|| !(bc >= 0 && bc < cCount)) continue;
            var cell = br * cCount + bc;
            if (BombAtCell[cell] >= 0) continue;
            var rawRem = obs.BombRemainingMsAt(i);
            var effectiveRem = (int)(Math.Clamp(((CellFlameRemMs[cell] > 0 ? 0L : (!obs.BombIsMovingAt(i) && IsPinTile[cell] ? 0L : (obs.BombIsMovingAt(i) ? rawRem + (IsPinTile[cell] ? 0L : obs.BombLandingFuseMsAt(i)) : (obs.BombIsRemoteAt(i) ? Math.Min(rawRem, RemoteAssumedMs) : rawRem))))), 0L, (long)(MaxHorizonMs)));
            if (detonateBombId >= 0 && obs.BombIdAt(i) == detonateBombId) {
                var forced = Math.Clamp(detonateAtMs, 0, MaxHorizonMs);
                if (forced < effectiveRem) effectiveRem = forced;
            }
            BombCell[n] = cell;
            BombPower[n] = Math.Clamp(obs.BombPowerAt(i), 1, 15);
            BombOwner[n] = obs.BombOwnerAt(i);
            BombExplodeMs[n] = effectiveRem;
            _bombProcessed[n] = false;
            BombAtCell[cell] = n;
            n++;
        }
        // 2) 装载可选假想泡 #1 / #2
        if (extraCell1 >= 0) {
            if (n >= MaxBombs || extraCell1 >= CellCount) return false;
            if (BombAtCell[extraCell1] >= 0 || Terrain[extraCell1] != TerrainEmpty) return false;
            BombCell[n] = extraCell1;
            BombPower[n] = Math.Clamp(extraPower1, 1, 15);
            BombOwner[n] = extraOwner1;
            BombExplodeMs[n] = (CellFlameRemMs[extraCell1] > 0 || IsPinTile[extraCell1] ? 0 : Math.Clamp(extraFuseMs1, 0, MaxHorizonMs));
            _bombProcessed[n] = false;
            BombAtCell[extraCell1] = n;
            n++;
        }
        if (extraCell2 >= 0) {
            if (n >= MaxBombs || extraCell2 >= CellCount) return false;
            if (BombAtCell[extraCell2] >= 0 || Terrain[extraCell2] != TerrainEmpty) return false;
            BombCell[n] = extraCell2;
            BombPower[n] = Math.Clamp(extraPower2, 1, 15);
            BombOwner[n] = extraOwner2;
            BombExplodeMs[n] = (CellFlameRemMs[extraCell2] > 0 || IsPinTile[extraCell2] ? 0 : Math.Clamp(extraFuseMs2, 0, MaxHorizonMs));
            _bombProcessed[n] = false;
            BombAtCell[extraCell2] = n;
            n++;
        }
        BombCount = n;
        var flameMs = Math.Clamp((int)(obs.FlameWindowMs), 100, 3_000);
        // 3) 按最早引爆时刻贪心展开水柱与连锁引爆
        for (int step = 0, stepLimit = n; step < stepLimit; step++) {
            var bestIdx = -1;
            var bestTime = InfTime;
            for (int i = 0, iLimit = n; i < iLimit; i++) {
                if (!_bombProcessed[i] && BombExplodeMs[i] < bestTime) {
                    bestTime = BombExplodeMs[i];
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) break;
            _bombProcessed[bestIdx] = true;
            var center = BombCell[bestIdx];
            var power = BombPower[bestIdx];
            var bit = 1L << bestIdx;
            CellBombMask[center] = CellBombMask[center] | bit;
            var cr = center / cCount;
            var cc = center % cCount;
            for (int d = 0, dLimit = 4; d < dLimit; d++) {
                var dr = DirDr[d];
                var dc = DirDc[d];
                for (int dist = 1, distLimit = power; dist <= distLimit; dist++) {
                    var nr = cr + dr * dist;
                    var nc = cc + dc * dist;
                    if (!(nr >= 0 && nr < rCount)|| !(nc >= 0 && nc < cCount)) break;
                    var ncIdx = nr * cCount + nc;
                    var t = Terrain[ncIdx];
                    // 只有墙截断水柱；铁丝网（TERRAIN_BARBED_WIRE）挡人不挡火，射线照常穿过。
                    if (t == TerrainWall) break;
                    if (t == TerrainBox && SimBoxHp[ncIdx] > 0) {
                        CellBombMask[ncIdx] = CellBombMask[ncIdx] | bit;
                        SimBoxHp[ncIdx]--;
                        if (SimBoxHp[ncIdx] == 0 && bestTime < BoxDestroyMs[ncIdx]) {
                            BoxDestroyMs[ncIdx] = bestTime;
                        }
                        break;
                    }
                    CellBombMask[ncIdx] = CellBombMask[ncIdx] | bit;
                    var other = BombAtCell[ncIdx];
                    if (other >= 0 && other != bestIdx && !_bombProcessed[other] && BombExplodeMs[other] > bestTime) {
                        BombExplodeMs[other] = bestTime;
                    }
                }
            }
        }
        for (int i = 0, iLimit = n; i < iLimit; i++) {
            var endMs = Math.Min((BombExplodeMs[i] + flameMs), MaxHorizonMs);
            BombFlameEndMs[i] = endMs;
            if (endMs > maxEvent) maxEvent = endMs;
        }
        LatestEventMs = maxEvent;
        // 4) 构建每格 82 桶危险前缀和（安全格走 fast-path）
        for (int cell = 0, cellLimit = CellCount; cell < cellLimit; cell++) {
            var baseValue = cell * Buckets;
            var mask = CellBombMask[cell];
            var fRem = CellFlameRemMs[cell];
            if (mask == 0L && fRem == 0) {
                Array.Fill(DangerPrefix, (byte)(0), baseValue, (baseValue + Buckets) - (baseValue));
                continue;
            }
            DangerPrefix[baseValue] = 0;
            var acc = 0;
            for (int b = 0, bLimit = MaxBucketIndex + 1; b < bLimit; b++) {
                var tStart = b * BucketMs;
                var tEnd = tStart + BucketMs;
                var unsafeValue = tStart < fRem;
                if (!unsafeValue && mask != 0L) {
                    var remMask = mask;
                    while (remMask != 0L) {
                        var bIdx = System.Numerics.BitOperations.TrailingZeroCount(remMask);
                        remMask = remMask & (remMask - 1L);
                        if (BombExplodeMs[bIdx] < tEnd && BombFlameEndMs[bIdx] > tStart) {
                            unsafeValue = true;
                            break;
                        }
                    }
                }
                if (unsafeValue) acc++;
                DangerPrefix[baseValue + b + 1] = (byte)(acc);
            }
        }
        return true;
    }

    // O(1) 查询桶区间 `[b0, b1]`（闭区间，每桶 100ms）内该格是否存在任意火焰危险。
    public bool IsUnsafeBucketRange(int cell, int b0, int b1) {
        if (!(cell >= 0 && cell < CellCount)) return true;
        if (b0 > b1) return false;
        var start = Math.Clamp(b0, 0, MaxBucketIndex);
        var end = Math.Clamp(b1, 0, MaxBucketIndex);
        var baseValue = cell * Buckets;
        return DangerPrefix[baseValue + end + 1] != DangerPrefix[baseValue + start];
    }

    // O(1) 查询时间区间 `[t0Ms, t1Ms]` 内该格是否存在任意火焰危险。
    public bool IsUnsafeMsRange(int cell, int t0Ms, int t1Ms) {
        if (!(cell >= 0 && cell < CellCount)|| t1Ms < t0Ms) return !(cell >= 0 && cell < CellCount);
        var b0 = Math.Min((Math.Max(t0Ms, 0) / BucketMs), MaxBucketIndex);
        var b1 = Math.Min((Math.Max(t1Ms, 0) / BucketMs), MaxBucketIndex);
        return IsUnsafeBucketRange(cell, b0, b1);
    }

    // 某格在全时间轴（0..latestEventMs）内是否会被波及。
    public bool IsUnsafeEver(int cell) {
        if (LatestEventMs <= 0) return false;
        var endBucket = Math.Min((LatestEventMs / BucketMs), MaxBucketIndex);
        return IsUnsafeBucketRange(cell, 0, endBucket);
    }

    // 某格在 `timeMs` 时刻是否允许角色进入（考虑穿箱载具、即将被炸开的箱子与水泡）。
    public bool IsPassableAt(int cell, int timeMs, bool canPassBox, bool avoidObstacles) {
        if (!(cell >= 0 && cell < CellCount)) return false;
        var t = Terrain[cell];
        if (BlocksMove(t)) return false;
        if (t == TerrainBox && !canPassBox && BoxDestroyMs[cell] >= timeMs) return false;
        var bIdx = BombAtCell[cell];
        if (bIdx >= 0 && BombExplodeMs[bIdx] >= timeMs) return false;
        if (avoidObstacles && HasObstacle[cell]) return false;
        return true;
    }

    // 计算某格在 `bucket` 时刻四向可安全进入的逃生方向数（0..4）。
    public int CountEscapeDirs(int cell, int bucket, bool canPassBox, bool avoidObstacles, int blockedMask = 0) {
        if (!(cell >= 0 && cell < CellCount)) return 0;
        var r = cell / Cols;
        var c = cell % Cols;
        var timeMs = bucket * BucketMs;
        var count = 0;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            if ((blockedMask & (1 << d)) != 0) continue;
            var nr = r + DirDr[d];
            var nc = c + DirDc[d];
            if (!(nr >= 0 && nr < Rows)|| !(nc >= 0 && nc < Cols)) continue;
            var nCell = nr * Cols + nc;
            if (!IsPassableAt(nCell, timeMs, canPassBox, avoidObstacles)) continue;
            if (!IsUnsafeBucketRange(nCell, bucket, bucket)) {
                count++;
            }
        }
        return count;
    }

    // 判断某格是否被指定下标的水泡覆盖。
    public bool IsCellHitByBomb(int cell, int bombIdx) {
        if (!(cell >= 0 && cell < CellCount)|| !(bombIdx >= 0 && bombIdx < MaxBombs)) return false;
        return (CellBombMask[cell] & (1L << bombIdx)) != 0L;
    }

    //
    // O(power) 零分配局域逃生快检：判断在 `cell` 放置威力 `power` 的水泡后，
    // 是否存在至少一条在 `maxEscapeSteps` 步内拐出十字水柱或走出射程外的安全脱身通道。
    //
    public bool HasLocalEscapeForBomb(int cell, int power, int maxEscapeSteps, bool canPassBox, bool avoidObstacles = false) {
        if (!(cell >= 0 && cell < CellCount)) return false;
        if (Terrain[cell] != TerrainEmpty || BombAtCell[cell] >= 0) return false;
        var maxSteps = Math.Max(maxEscapeSteps, 1);
        var effPower = Math.Clamp(power, 1, 15);
        var scanLimit = Math.Min(effPower + 1, maxSteps);
        var r = cell / Cols;
        var c = cell % Cols;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dr = DirDr[d];
            var dc = DirDc[d];
            for (int step = 1, stepLimit = scanLimit; step <= stepLimit; step++) {
                var nr = r + dr * step;
                var nc = c + dc * step;
                if (!(nr >= 0 && nr < Rows)|| !(nc >= 0 && nc < Cols)) break;
                var nCell = nr * Cols + nc;
                if (!IsPassableAt(nCell, 0, canPassBox, avoidObstacles)) break;
                if (IsUnsafeBucketRange(nCell, 0, 2)) break;
                if (step > effPower) return true;
                if (step + 1 <= maxSteps) {
                    var pr1 = nr + dc;
                    var pc1 = nc + dr;
                    if ((pr1 >= 0 && pr1 < Rows)&& (pc1 >= 0 && pc1 < Cols)) {
                        var pCell1 = pr1 * Cols + pc1;
                        if (IsPassableAt(pCell1, 0, canPassBox, avoidObstacles) &&
                                                    !IsUnsafeBucketRange(pCell1, 0, 2)) {
                            return true;
                        }
                    }
                    var pr2 = nr - dc;
                    var pc2 = nc - dr;
                    if ((pr2 >= 0 && pr2 < Rows)&& (pc2 >= 0 && pc2 < Cols)) {
                        var pCell2 = pr2 * Cols + pc2;
                        if (IsPassableAt(pCell2, 0, canPassBox, avoidObstacles) &&
                                                    !IsUnsafeBucketRange(pCell2, 0, 2)) {
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }

    // 计算如果在 `cell` 放一颗威力为 `power` 的泡，能直接击中多少个当前尚未安排被炸毁的箱子。
    public int CountNewBoxesHitAt(int cell, int power) {
        if (!(cell >= 0 && cell < CellCount)|| Terrain[cell] != TerrainEmpty) return 0;
        var r = cell / Cols;
        var c = cell % Cols;
        var hits = 0;
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dr = DirDr[d];
            var dc = DirDc[d];
            for (int step = 1, stepLimit = power; step <= stepLimit; step++) {
                var nr = r + dr * step;
                var nc = c + dc * step;
                if (!(nr >= 0 && nr < Rows)|| !(nc >= 0 && nc < Cols)) break;
                var nCell = nr * Cols + nc;
                var t = Terrain[nCell];
                if (t == TerrainWall) break;
                if (t == TerrainBox) {
                    if (BoxDestroyMs[nCell] == InfTime) hits++;
                    break;
                }
            }
        }
        return hits;
    }

    public const int BucketMs = 100;

    public const int MaxBucketIndex = 80;

    public const int Buckets = MaxBucketIndex + 2;

    public const int MaxHorizonMs = MaxBucketIndex * BucketMs;

    public const int MaxBombs = 64;

    public const int InfTime = 0x3FFFFFFF;

    public const long RemoteAssumedMs = 500L;

    public const byte TerrainEmpty = 0;

    public const byte TerrainWall = 1;

    public const byte TerrainBox = 2;

    public const byte TerrainBarbedWire = 3;

    // 该地形是否阻挡角色移动（墙与铁丝网；箱子另按耐久/穿箱能力单独判定）。
    public static bool BlocksMove(byte t) => t == TerrainWall || t == TerrainBarbedWire;

    // 方向顺序与 [BotMoveDirection] 对齐：0=LEFT, 1=UP, 2=RIGHT, 3=DOWN。
    public static readonly int[] DirDr = new[] { 0, -1, 0, 1 };

    public static readonly int[] DirDc = new[] { -1, 0, 1, 0 };

    public static readonly BotMoveDirection[] DirEnums = new[] { BotMoveDirection.Left, BotMoveDirection.Up, BotMoveDirection.Right, BotMoveDirection.Down };

    public static int OppositeDirIndex(int dirIdx) => (dirIdx + 2) & 3;

    public static int DirToIndex(BotMoveDirection dir) => ((Func<int>)(() => {
    var whenSubject = dir;
    if (whenSubject == BotMoveDirection.Left) {
    return 0;
    }
    if (whenSubject == BotMoveDirection.Up) {
    return 1;
    }
    if (whenSubject == BotMoveDirection.Right) {
    return 2;
    }
    if (whenSubject == BotMoveDirection.Down) {
    return 3;
    }
    if (whenSubject == BotMoveDirection.None) {
    return -1;
    }
    throw new InvalidOperationException();
    }))();

    // 估算角色走过一整格（40px）所需的真实毫秒数（5 档 167px/s ≈ 240ms -> 3 桶）。
    public static int StepTimeMs(long speedPxPerSec) {
        var spd = Math.Max(speedPxPerSec, 60L);
        return Math.Clamp((int)(((40_000L + spd - 1L) / spd)), 100, 700);
    }

    //
    // 计算从当前像素 `(posX, posY)` 走到相邻目标格 `(targetRow, targetCol)` 格心的真实毫秒数。
    //
    // 不把“朝目标方向已走过的偏移”也当惩罚相加，本方法按真实剩余曼哈顿像素计算，
    // 避免角色刚走出半格就因耗时虚增而误判逃生无解。
    //
    public static int FirstStepTimeMs(int posX, int posY, int targetRow, int targetCol, long speedPxPerSec) {
        var spd = Math.Max(speedPxPerSec, 60L);
        var tx = targetCol * 40;
        var ty = targetRow * 40 + 39;
        var distPx = Math.Abs(tx - posX) + Math.Abs(ty - posY);
        return Math.Clamp((int)(((distPx * 1000L + spd - 1L) / spd)), 60, 800);
    }
}
