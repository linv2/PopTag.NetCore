// 移植自 BnbEmu main/kotlin/bnbemu/server/sim/SimBoard.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using BnbEmu.Server.Data;
using BnbEmu.Server.Game;

namespace BnbEmu.Server.Game.Sim;

//
// 零锁、全原语数组实现的权威棋盘状态（由 [BattleSimulation] 持有）：
// - 地形、火焰窗口、地面道具、地面陷阱全部使用定长扁平数组，所有空间查询均为 O(1) 无装箱；
// - 火焰过期判定直接对比 `nowMs <= flameExpireAt[idx]`，无需 `HashMap` 与 `pruneExpiredFlames` 扫描；
// - 火焰传播与连锁危险时间图全部复用预分配缓冲区，单帧零堆分配。
//
public sealed class SimBoard {
    public int Width { get; }

    public int Height { get; }

    public long FlameWindowMs { get; set; }

    public SimBoard(int width, int height, long flameWindowMs = DefaultFlameWindowMs) {
        Width = width;
        Height = height;
        FlameWindowMs = flameWindowMs;
        CellCount = width * height;
        _tileKindOrd = new byte[CellCount];
        _tileHp = new byte[CellCount];
        _blockTileId = Enumerable.Range(0, CellCount).Select(it => unchecked((short)(-1))).ToArray();
        _pinTileAtCell = new bool[CellCount];
        _movableBoxSeqAtCell = Enumerable.Range(0, CellCount).Select(it => -1).ToArray();
        _boxSlideUntilAtCell = new long[CellCount];
        _hiddenItemSeq = Enumerable.Range(0, CellCount).Select(it => unchecked((short)(-1))).ToArray();
        _hiddenItemType = Enumerable.Range(0, CellCount).Select(it => unchecked((short)(-1))).ToArray();
        _flameExpireAt = Enumerable.Range(0, CellCount).Select(it => long.MinValue).ToArray();
        _flameOwnerAt = Enumerable.Range(0, CellCount).Select(it => unchecked((byte)(-1))).ToArray();
        _obstacleAtCell = Enumerable.Range(0, CellCount).Select(it => unchecked((short)(-1))).ToArray();
        _itemSeqAtCell = Enumerable.Range(0, CellCount).Select(it => -1).ToArray();
        _itemTypeAtCell = Enumerable.Range(0, CellCount).Select(it => -1).ToArray();
        _itemSpawnedAtCell = new long[CellCount];
        _activeItemCells = new int[CellCount];
        _activeItemPosInList = Enumerable.Range(0, CellCount).Select(it => -1).ToArray();
        ActiveItemCount = 0;
        _revealedFast = new bool[SeqFastLimit];
        _revealedOverflow = null;
        _itemTypeBySeqFast = Enumerable.Range(0, SeqFastLimit).Select(it => unchecked((short)(-1))).ToArray();
        _itemTypeBySeqOverflow = null;
        FlameScratch = new int[CellCount];
        _waveMark = new byte[CellCount];
        _waveOpenCells = new int[CellCount];
        _waveOpenOwners = new int[CellCount];
        _waveBlockedCells = new int[CellCount];
        _waveBlockedOwners = new int[CellCount];
        WaveOpenCount = 0;
        _waveBlockedCount = 0;
        DangerBuf = Enumerable.Range(0, CellCount).Select(it => DangerSafe).ToArray();
        _dangerBombCells = new int[MaxDangerBombs];
        _dangerBlastOffsets = new int[MaxDangerBombs];
        _dangerBlastLens = new int[MaxDangerBombs];
        _dangerExpire = new long[MaxDangerBombs];
        _dangerBlastFlat = new int[MaxDangerBombs * 64];
    }

    public int CellCount { get; }

    private readonly byte[] _tileKindOrd;

    private readonly byte[] _tileHp;

    private readonly short[] _blockTileId;

    // ground 层固定钉子/地刺格（与 block 层正交；箱子被炸开/推走后钉子依然保留）。
    private readonly bool[] _pinTileAtCell;

    //
    // 可移动箱子在客户端 `CGameMap` 数组 (`map + 0x19A23C + 4*seq`) 中的 0-based 序号（非可推箱为 `-1`）。
    // 开局按行主序 (`row * width + col`) 为所有 [TileKind.MOVABLE_BOX] 顺序编号，与 CA.exe `LoadMap` 完全一致；
    // 推箱位移时随箱子迁移至目标格，被炸毁/电钻清除时归 `-1`。
    //
    private readonly int[] _movableBoxSeqAtCell;

    // 可移动箱子单格滑行动画结束时刻（ms）；`nowMs < boxSlideUntilAtCell[idx]` 时客户端 `sub_54CABA` 拒绝再次推动该箱。
    private readonly long[] _boxSlideUntilAtCell;

    private readonly short[] _hiddenItemSeq;

    private readonly short[] _hiddenItemType;

    // 单格火焰过期时间（ms）；`Long.MIN_VALUE` 表示无火，活跃当且仅当 `nowMs <= flameExpireAt[idx]`。
    private readonly long[] _flameExpireAt;

    // 制造当前火焰的槽位编号（`-1` 表示未知/环境），用于进化与 RL 击杀归因。
    private readonly byte[] _flameOwnerAt;

    // 地面陷阱类型（`-1` 表示无障碍）。
    private readonly short[] _obstacleAtCell;

    // 地面道具空间索引（O(1) 查格 + 紧凑列表零分配遍历）。
    private readonly int[] _itemSeqAtCell;

    private readonly int[] _itemTypeAtCell;

    private readonly long[] _itemSpawnedAtCell;

    private readonly int[] _activeItemCells;

    private readonly int[] _activeItemPosInList;

    public int ActiveItemCount { get; private set; }

    private readonly bool[] _revealedFast;

    private HashSet<int>? _revealedOverflow;

    // 预计算 itemSeq -> itemType 权威表（0..1023 走 O(1) 数组，超出走溢出表）。
    private readonly short[] _itemTypeBySeqFast;

    private Dictionary<int, int>? _itemTypeBySeqOverflow;

    // 可复用的水柱格输出缓冲区（每次 [explodeAt] / [computeFlameCellsInto] 覆盖前 `count` 项）。
    public int[] FlameScratch { get; }

    // 两阶段波次引爆缓冲区（对齐 CA.exe sub_565E9F: Phase 1 展开并截断全波水柱，Phase 2 统一清道具与消块）
    private readonly byte[] _waveMark;

    private readonly int[] _waveOpenCells;

    private readonly int[] _waveOpenOwners;

    private readonly int[] _waveBlockedCells;

    private readonly int[] _waveBlockedOwners;

    internal int WaveOpenCount { get; private set; }

    private int _waveBlockedCount;

    // 可复用的逐格危险时间图缓冲区（行主序 `width * height`）。
    public int[] DangerBuf { get; }

    // DangerMap 预分配工作区（零 GC）
    private readonly int[] _dangerBombCells;

    private readonly int[] _dangerBlastOffsets;

    private readonly int[] _dangerBlastLens;

    private readonly long[] _dangerExpire;

    private readonly int[] _dangerBlastFlat;

    public bool InBounds(int row, int col) => (row >= 0 && row < Height)&& (col >= 0 && col < Width);

    public int CellIndex(int row, int col) => row * Width + col;

    public int RowOf(int cellIndex) => cellIndex / Width;

    public int ColOf(int cellIndex) => cellIndex % Width;

    // 从初始地形与预计算道具重置整张棋盘（复用全部数组，适合 RL reset 高频调用）。
    public void Reset(InitialCellTile[] initialTiles, PrecomputedMapItems? precomputedItems = null) {
        var precomputedItemsResolved = precomputedItems ?? PrecomputedMapItems.Empty;
        ClearDynamicState();
        Array.Fill(_itemTypeBySeqFast, unchecked((short)(-1)));
        _itemTypeBySeqOverflow?.Clear();
        foreach (var (seq, type) in precomputedItemsResolved.ItemTypeBySeq) {
            PutItemTypeBySeq(seq, type);
        }
        var hiddenArr = precomputedItemsResolved.CellHiddenItems;
        var nextMovableBoxSeq = 0;
        for (int idx = 0, idxLimit = CellCount; idx < idxLimit; idx++) {
            var src = initialTiles.GetOrNull(idx) ?? InitialCellTile.Empty;
            var hidden = hiddenArr.GetOrNull(idx);
            _tileKindOrd[idx] = (byte)((int)src.Kind);
            _tileHp[idx] = (byte)(Math.Clamp(src.Durability, 0, 127));
            _blockTileId[idx] = (short)(src.BlockTileId);
            _pinTileAtCell[idx] = src.IsPinTile;
            _movableBoxSeqAtCell[idx] = (src.Kind == TileKind.MovableBox ? nextMovableBoxSeq++ : -1);
            _boxSlideUntilAtCell[idx] = 0L;
            _hiddenItemSeq[idx] = (short)((hidden?.ItemSeq ?? -1));
            _hiddenItemType[idx] = (short)((hidden?.ItemType ?? -1));
        }
        foreach (var entry in precomputedItemsResolved.InitialGroundItems) {
            if (entry.ItemSeq >= 0 && InBounds(entry.Row, entry.Col)) {
                var idx = CellIndex(entry.Row, entry.Col);
                if (PlaceGroundItemAtCell(idx, entry.ItemSeq, entry.ItemType, 0L)) {
                    MarkRevealed(entry.ItemSeq);
                }
            }
        }
    }

    public void ClearDynamicState() {
        Array.Fill(_flameExpireAt, long.MinValue);
        Array.Fill(_flameOwnerAt, unchecked((byte)(-1)));
        Array.Fill(_obstacleAtCell, unchecked((short)(-1)));
        Array.Fill(_boxSlideUntilAtCell, 0L);
        for (int i = 0, iLimit = ActiveItemCount; i < iLimit; i++) {
            var idx = _activeItemCells[i];
            _itemSeqAtCell[idx] = -1;
            _itemTypeAtCell[idx] = -1;
            _itemSpawnedAtCell[idx] = 0L;
            _activeItemPosInList[idx] = -1;
        }
        ActiveItemCount = 0;
        Array.Fill(_revealedFast, false);
        _revealedOverflow?.Clear();
        Array.Fill(_waveMark, (byte)(WaveNone));
        WaveOpenCount = 0;
        _waveBlockedCount = 0;
    }

    // ========================================================================
    // 地形查询与动态变更 (全部 O(1) 无锁)
    // ========================================================================
    public TileKind TileKindAt(int row, int col) {
        if (!InBounds(row, col)) return TileKind.Wall;
        return _tileKinds[(int)(_tileKindOrd[CellIndex(row, col)])];
    }

    public TileKind TileKindAtIndex(int idx) => _tileKinds[(int)(_tileKindOrd[idx])];

    public bool IsWalkable(int row, int col) => TileKindAt(row, col).Walkable();

    public bool IsDestructible(int row, int col) => TileKindAt(row, col).Destructible();

    public int TileHpAt(int row, int col) {
        if (!InBounds(row, col)) return 0;
        return (int)(_tileHp[CellIndex(row, col)]);
    }

    public bool IsPinTileAt(int row, int col) => InBounds(row, col) && _pinTileAtCell[CellIndex(row, col)];

    public bool IsPinTileAtIndex(int idx) => (idx >= 0 && idx < CellCount)&& _pinTileAtCell[idx];

    //
    // 沿 `(fromRow, fromCol) -> (toRow, toCol)` 的正交射线（含首尾）查找第一颗固定钉子格。
    // 命中返回打包坐标 `(row shl 16) or col`（无堆分配），未命中或非正交路径返回 `-1`。
    //
    public int FindFirstPinTileOnRay(int fromRow, int fromCol, int toRow, int toCol) {
        var dr = toRow - fromRow;
        var dc = toCol - fromCol;
        if (dr != 0 && dc != 0) return -1;
        var stepR = dr.CompareTo(0);
        var stepC = dc.CompareTo(0);
        var steps = Math.Max(Math.Abs(dr), Math.Abs(dc));
        for (int s = 0, sLimit = steps; s <= sLimit; s++) {
            var r = fromRow + stepR * s;
            var c = fromCol + stepC * s;
            if (!InBounds(r, c)) break;
            if (_pinTileAtCell[CellIndex(r, c)]) {
                return (r << 16) | (c & 0xFFFF);
            }
        }
        return -1;
    }

    public int MovableBoxSeqAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return _movableBoxSeqAtCell[CellIndex(row, col)];
    }

    public bool IsMovableBoxSliding(int row, int col, long nowMs) {
        if (!InBounds(row, col)) return false;
        var idx = CellIndex(row, col);
        return _tileKindOrd[idx] == _tileMovableBoxOrd && nowMs < _boxSlideUntilAtCell[idx];
    }

    public int BoxSlideRemainingMsAt(int row, int col, long nowMs) {
        if (!InBounds(row, col)) return 0;
        var idx = CellIndex(row, col);
        if (_tileKindOrd[idx] != _tileMovableBoxOrd) return 0;
        var rem = _boxSlideUntilAtCell[idx] - nowMs;
        return (rem <= 0L ? 0 : (int)(Math.Min(rem, (long)(int.MaxValue))));
    }

    //
    // 棋盘侧判定目标格 `(row, col)` 是否允许被可移动箱子推入（不含水泡与角色占位，这两项由 [BattleSimulation] 校验）：
    // 对齐 CA.exe `sub_54CABA` / `sub_5618B3` / `sub_56133D`：
    // - 界内、地板或可穿行草丛 (`walkable`)；
    // - 无地面陷阱/障碍物 (`obstacleAtCell < 0`)；
    // - 无不可覆盖特殊道具 (`itemType == 138 || 139` 阻挡，常规地面道具会被压毁)。
    //
    public bool CanMovableBoxEnterCell(int row, int col) {
        if (!InBounds(row, col)) return false;
        var idx = CellIndex(row, col);
        if (!_tileKinds[(int)(_tileKindOrd[idx])].Walkable()) return false;
        if (_obstacleAtCell[idx] >= 0) return false;
        if (_itemSeqAtCell[idx] >= 0) {
            var t = _itemTypeAtCell[idx];
            if (t == UnoverridableItemType || t == UnoverridableItemTypeAlt) return false;
        }
        return true;
    }

    public void OnBoxDestroyed(int row, int col) {
        if (!InBounds(row, col)) return;
        var idx = CellIndex(row, col);
        var kind = _tileKinds[(int)(_tileKindOrd[idx])];
        if (kind == TileKind.Box || kind == TileKind.MovableBox || kind == TileKind.Wall) {
            _tileKindOrd[idx] = _tileEmptyOrd;
            _tileHp[idx] = 0;
            _blockTileId[idx] = -1;
            _movableBoxSeqAtCell[idx] = -1;
            _boxSlideUntilAtCell[idx] = 0L;
            _hiddenItemSeq[idx] = -1;
            _hiddenItemType[idx] = -1;
        }
    }

    public void OnBoxMoved(int fromRow, int fromCol, int toRow, int toCol, long slideUntilMs = 0L, int explicitBoxSeq = -1) {
        if (!InBounds(fromRow, fromCol) || !InBounds(toRow, toCol)) return;
        var srcIdx = CellIndex(fromRow, fromCol);
        var dstIdx = CellIndex(toRow, toCol);
        if (srcIdx == dstIdx) return;
        var movedHp = (byte)((int)(_tileHp[srcIdx]).Let(it => (it > 0 ? it : 1)));
        var movedBlockId = _blockTileId[srcIdx];
        var movedBoxSeq = _movableBoxSeqAtCell[srcIdx].Let(it => (it >= 0 ? it : explicitBoxSeq));
        var movedSeq = _hiddenItemSeq[srcIdx];
        var movedType = _hiddenItemType[srcIdx];
        _tileKindOrd[srcIdx] = _tileEmptyOrd;
        _tileHp[srcIdx] = 0;
        _blockTileId[srcIdx] = -1;
        _movableBoxSeqAtCell[srcIdx] = -1;
        _boxSlideUntilAtCell[srcIdx] = 0L;
        _hiddenItemSeq[srcIdx] = -1;
        _hiddenItemType[srcIdx] = -1;
        // 对齐客户端 CA.exe 0x00565110: 推箱盖住目标格时同步销毁该格原地面道具
        if (_itemSeqAtCell[dstIdx] >= 0) {
            RemoveGroundItemAtIndex(dstIdx);
        }
        _tileKindOrd[dstIdx] = _tileMovableBoxOrd;
        _tileHp[dstIdx] = movedHp;
        _blockTileId[dstIdx] = movedBlockId;
        _movableBoxSeqAtCell[dstIdx] = movedBoxSeq;
        _boxSlideUntilAtCell[dstIdx] = slideUntilMs;
        _hiddenItemSeq[dstIdx] = movedSeq;
        _hiddenItemType[dstIdx] = movedType;
    }

    public void OnDrill(int row, int col, long nowMs, BattleEventSink? sink = null, int ownerSlotId = -1) {
        if (!InBounds(row, col)) return;
        var idx = CellIndex(row, col);
        var kind = _tileKinds[(int)(_tileKindOrd[idx])];
        if (kind.Destructible()) {
            DestroyBoxAndReveal(row, col, idx, nowMs, ownerSlotId, sink);
        }
        _obstacleAtCell[idx] = -1;
    }

    public IReadOnlyList<TileKind> SnapshotTiles() => new List<TileKind>(CellCount).Apply(it => {
    for (int i = 0, iLimit = CellCount; i < iLimit; i++) it.Add(_tileKinds[(int)(_tileKindOrd[i])]);
        });

    // ========================================================================
    // 精确十字水柱传播、火焰窗口与零分配危险时间图
    // ========================================================================
    // 将水柱格写入 [outBuf][outOffset]，返回写入数量。
    public int ComputeFlameCellsInto(int centerRow, int centerCol, int power, int[]? outBuf = null, int outOffset = 0) {
        var outBufResolved = outBuf ?? FlameScratch;
        if (!InBounds(centerRow, centerCol)) return 0;
        var effPower = Math.Max(power, 1);
        var count = 0;
        outBufResolved[outOffset + count++] = CellIndex(centerRow, centerCol);
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dr = _dirDr[d];
            var dc = _dirDc[d];
            for (int step = 1, stepLimit = effPower; step <= stepLimit; step++) {
                var r = centerRow + dr * step;
                var c = centerCol + dc * step;
                if (!InBounds(r, c)) break;
                var idx = CellIndex(r, c);
                if (_tileKinds[(int)(_tileKindOrd[idx])].BlocksFlame()) break;
                outBufResolved[outOffset + count++] = idx;
            }
        }
        return count;
    }

    public IReadOnlyList<int> ComputeFlameCells(int centerRow, int centerCol, int power) {
        var count = ComputeFlameCellsInto(centerRow, centerCol, power);
        var output = new List<int>(count);
        for (int i = 0, iLimit = count; i < iLimit; i++) output.Add(FlameScratch[i]);
        return output;
    }

    // 获取当前引爆波次中第 [index] 个水柱格的扁平格下标。
    internal int WaveOpenCellAt(int index) => _waveOpenCells[index];

    //
    // 开始一轮两阶段波次引爆（对齐客户端 `CA.exe sub_565E9F`）：
    // - Phase 1 调用一次或多次 [expandExplosionWave]，在**不破坏箱子**的前提下计算整波 BFS 水柱与阻挡边界；
    // - Phase 2 调用 [commitExplosionWave]，统一写入火焰窗口、烧毁旧地面道具并结算阻挡箱耐久/破箱。
    //
    internal void BeginExplosionWave() {
        for (int i = 0, iLimit = WaveOpenCount; i < iLimit; i++) _waveMark[_waveOpenCells[i]] = WaveNone;
        for (int i = 0, iLimit = _waveBlockedCount; i < iLimit; i++) _waveMark[_waveBlockedCells[i]] = WaveNone;
        WaveOpenCount = 0;
        _waveBlockedCount = 0;
    }

    //
    // Phase 1：在当前未变更的棋盘地形上展开一颗水泡的十字水柱，并记录首碰的阻挡格（不立即拆箱）。
    //
    internal void ExpandExplosionWave(int centerRow, int centerCol, int power, int ownerSlotId = -1) {
        if (!InBounds(centerRow, centerCol)) return;
        var centerIdx = CellIndex(centerRow, centerCol);
        if (_waveMark[centerIdx] == WaveNone) {
            _waveMark[centerIdx] = WaveOpen;
            _waveOpenOwners[WaveOpenCount] = ownerSlotId;
            _waveOpenCells[WaveOpenCount++] = centerIdx;
        }
        var effPower = Math.Max(power, 1);
        for (int d = 0, dLimit = 4; d < dLimit; d++) {
            var dr = _dirDr[d];
            var dc = _dirDc[d];
            for (int step = 1, stepLimit = effPower; step <= stepLimit; step++) {
                var r = centerRow + dr * step;
                var c = centerCol + dc * step;
                if (!InBounds(r, c)) break;
                var idx = CellIndex(r, c);
                var mark = _waveMark[idx];
                if (mark == WaveBlocked) break;
                if (_tileKinds[(int)(_tileKindOrd[idx])].BlocksFlame()) {
                    _waveMark[idx] = WaveBlocked;
                    _waveBlockedOwners[_waveBlockedCount] = ownerSlotId;
                    _waveBlockedCells[_waveBlockedCount++] = idx;
                    break;
                }
                if (mark == WaveNone) {
                    _waveMark[idx] = WaveOpen;
                    _waveOpenOwners[WaveOpenCount] = ownerSlotId;
                    _waveOpenCells[WaveOpenCount++] = idx;
                }
            }
        }
    }

    //
    // Phase 2：提交整波水柱结果，写入 [flameExpireAt]、烧毁火焰格旧道具，并对每处首碰箱格统一扣血/破箱一次。
    //
    // @return 本波次覆盖的开放水柱格总数（并同步写入 [flameScratch][0 until returnValue]）。
    //
    internal int CommitExplosionWave(long nowMs, BattleEventSink? sink = null) {
        var openCount = WaveOpenCount;
        var expiresAt = nowMs + FlameWindowMs;
        for (int i = 0, iLimit = openCount; i < iLimit; i++) {
            var idx = _waveOpenCells[i];
            FlameScratch[i] = idx;
            var prev = _flameExpireAt[idx];
            if (expiresAt >= prev) {
                _flameExpireAt[idx] = expiresAt;
                _flameOwnerAt[idx] = (byte)(_waveOpenOwners[i]);
            }
            if (_itemSeqAtCell[idx] >= 0 && _itemSpawnedAtCell[idx] < nowMs) {
                RemoveGroundItemAtIndex(idx);
            }
            _waveMark[idx] = WaveNone;
        }
        for (int i = 0, iLimit = _waveBlockedCount; i < iLimit; i++) {
            var idx = _waveBlockedCells[i];
            var kind = _tileKinds[(int)(_tileKindOrd[idx])];
            if (kind == TileKind.Box || kind == TileKind.MovableBox) {
                var hp = (int)(_tileHp[idx]);
                if (hp > 1) {
                    _tileHp[idx] = (byte)((hp - 1));
                } else {
                    DestroyBoxAndReveal(RowOf(idx), ColOf(idx), idx, nowMs, _waveBlockedOwners[i], sink);
                }
            }
            _waveMark[idx] = WaveNone;
        }
        WaveOpenCount = 0;
        _waveBlockedCount = 0;
        return openCount;
    }

    //
    // 单泡水泡引爆登记（零堆分配，内部走 [beginExplosionWave] → [expandExplosionWave] → [commitExplosionWave]）：
    // 1. 计算精确十字水柱并写入 [flameScratch][0 until count] 与 [flameExpireAt]；
    // 2. 烧毁火焰格上先前存在的地面道具（`spawnedAtMs < nowMs`）；
    // 3. 扣减四向首个可破坏方块的耐久，归零时清为空地并揭示隐藏道具（触发 [sink] 的 `onBoxDestroyed`）。
    //
    // @return 本次火焰格数量（写入在 [flameScratch][0 until returnValue]）。
    //
    public int ExplodeAt(int centerRow, int centerCol, int power, long nowMs, int ownerSlotId = -1, BattleEventSink? sink = null) {
        BeginExplosionWave();
        ExpandExplosionWave(centerRow, centerCol, power, ownerSlotId);
        return CommitExplosionWave(nowMs, sink);
    }

    private void DestroyBoxAndReveal(int row, int col, int idx, long nowMs, int ownerSlotId, BattleEventSink? sink) {
        var seq = (int)(_hiddenItemSeq[idx]);
        var type = (int)(_hiddenItemType[idx]);
        _tileKindOrd[idx] = _tileEmptyOrd;
        _tileHp[idx] = 0;
        _blockTileId[idx] = -1;
        _movableBoxSeqAtCell[idx] = -1;
        _boxSlideUntilAtCell[idx] = 0L;
        _hiddenItemSeq[idx] = -1;
        _hiddenItemType[idx] = -1;
        var revealedSeq = -1;
        var revealedType = -1;
        if (seq >= 0 && type >= 0 && CanPlaceGroundItemAtCell(idx) && MarkRevealed(seq)) {
            PlaceGroundItemAtCell(idx, seq, type, nowMs);
            revealedSeq = seq;
            revealedType = type;
        }
        sink?.OnBoxDestroyed(row, col, revealedSeq, revealedType, ownerSlotId);
    }

    public bool IsCellOnFlame(int row, int col, long nowMs) {
        if (!InBounds(row, col)) return false;
        return nowMs <= _flameExpireAt[CellIndex(row, col)];
    }

    //
    // 单格当前活跃火焰距熄灭的剩余毫秒数：
    // - `0`：越界或当前无活跃火焰；
    // - `> 0`：当前正处于火焰伤害窗口内（恒满足 `flameRemainingMsAt > 0 ⇔ isCellOnFlame`）。
    //
    public int FlameRemainingMsAt(int row, int col, long nowMs) {
        if (!InBounds(row, col)) return 0;
        var expireAt = _flameExpireAt[CellIndex(row, col)];
        if (nowMs > expireAt) return 0;
        return (int)(Math.Clamp((expireAt - nowMs), 1L, (long)(int.MaxValue)));
    }

    public bool IsIndexOnFlame(int idx, long nowMs) => nowMs <= _flameExpireAt[idx];

    public int FlameOwnerAt(int row, int col, long nowMs) {
        if (!InBounds(row, col)) return -1;
        var idx = CellIndex(row, col);
        return (nowMs <= _flameExpireAt[idx] ? (int)(_flameOwnerAt[idx]) : -1);
    }

    //
    // 零分配计算整张棋盘的逐格危险时间图，结果直接写入 [dangerBuf]：
    // - `-1` ([DANGER_SAFE])：安全；
    // - `0`：活跃火焰或同帧即爆；
    // - `>0`：距最早水柱（含连锁引爆传导）到达该格的剩余毫秒。
    //
    public int[] ComputeDangerMapInto(SimBomb[] bombs, int activeBombCount, long nowMs) {
        var danger = DangerBuf;
        for (int idx = 0, idxLimit = CellCount; idx < idxLimit; idx++) {
            danger[idx] = (nowMs <= _flameExpireAt[idx] ? 0 : DangerSafe);
        }
        if (activeBombCount <= 0) return danger;
        var n = 0;
        var flatCursor = 0;
        for (int i = 0, iLimit = activeBombCount; i < iLimit; i++) {
            if (n >= MaxDangerBombs) break;
            var b = bombs[i];
            if (!b.Active || b.State == 0 || !InBounds(b.GridRow, b.GridCol)) continue;
            var cell = CellIndex(b.GridRow, b.GridCol);
            var maxNeed = 1 + Math.Max(b.Power, 1) * 4;
            if (flatCursor + maxNeed > _dangerBlastFlat.Length) break;
            var len = ComputeFlameCellsInto(b.GridRow, b.GridCol, b.Power, _dangerBlastFlat, flatCursor);
            _dangerBombCells[n] = cell;
            _dangerBlastOffsets[n] = flatCursor;
            _dangerBlastLens[n] = len;
            _dangerExpire[n] = ((danger[cell] == 0 ? nowMs : (!b.IsMoving && _pinTileAtCell[cell] ? nowMs : (b.IsMoving ? b.ExpireAtMs + (_pinTileAtCell[cell] ? 0L : b.LandingFuseMs) : (b.IsRemote ? nowMs + RemoteBombAssumedDangerMs : b.ExpireAtMs)))));
            flatCursor += len;
            n++;
        }
        if (n == 0) return danger;
        // 不动点连锁传导（零 HashSet 分配）
        var changed = true;
        var guard = 0;
        while (changed && guard < n) {
            changed = false;
            guard++;
            for (int i = 0, iLimit = n; i < iLimit; i++) {
                var ti = _dangerExpire[i];
                var off = _dangerBlastOffsets[i];
                var end = off + _dangerBlastLens[i];
                for (int j = 0, jLimit = n; j < jLimit; j++) {
                    if (i == j || ti >= _dangerExpire[j]) continue;
                    var targetCell = _dangerBombCells[j];
                    for (int k = off, kLimit = end; k < kLimit; k++) {
                        if (_dangerBlastFlat[k] == targetCell) {
                            _dangerExpire[j] = ti;
                            changed = true;
                            break;
                        }
                    }
                }
            }
        }
        // 投影最早危险时间到 dangerBuf
        for (int i = 0, iLimit = n; i < iLimit; i++) {
            var rawRemain = _dangerExpire[i] - nowMs;
            var remainMs = ((rawRemain <= 0L ? 0 : (rawRemain > int.MaxValue ? int.MaxValue : (int)(rawRemain))));
            var off = _dangerBlastOffsets[i];
            var end = off + _dangerBlastLens[i];
            for (int k = off, kLimit = end; k < kLimit; k++) {
                var idx = _dangerBlastFlat[k];
                var cur = danger[idx];
                if (cur == DangerSafe || remainMs < cur) {
                    danger[idx] = remainMs;
                }
            }
        }
        return danger;
    }

    // ========================================================================
    // 地面道具池 & 地面陷阱池 (O(1) 零分配)
    // ========================================================================
    public bool AddGroundItem(int itemSeq, int row, int col, int itemType, long nowMs) {
        if (itemSeq < 0 || !InBounds(row, col)) return false;
        var idx = CellIndex(row, col);
        if (!PlaceGroundItemAtCell(idx, itemSeq, itemType, nowMs)) return false;
        MarkRevealed(itemSeq);
        return true;
    }

    public int OnClientReportedGroundItem(int itemSeq, int row, int col, long nowMs) {
        if (!(itemSeq >= 0 && itemSeq < 0xFFFF)|| !InBounds(row, col)) return -2;
        var idx = CellIndex(row, col);
        if (!CanPlaceGroundItemAtCell(idx)) return -2;
        if (!MarkRevealed(itemSeq)) return -2;
        var resolvedType = ResolvePrecomputedItemType(itemSeq);
        PlaceGroundItemAtCell(idx, itemSeq, resolvedType, nowMs);
        return resolvedType;
    }

    public int ResolveItemType(int itemSeq) {
        var pre = ResolvePrecomputedItemType(itemSeq);
        if (pre >= 0) return pre;
        for (int i = 0, iLimit = ActiveItemCount; i < iLimit; i++) {
            var idx = _activeItemCells[i];
            if (_itemSeqAtCell[idx] == itemSeq) return _itemTypeAtCell[idx];
        }
        return -1;
    }

    //
    // 该 `itemSeq` 此刻是否仍有一个活着的地面道具实例。
    //
    // 客户端 `CItemMan` 拿 `itemSeq` 当实例身份（同 seq 落在新格会把旧格那件"搬"过去，见
    // [placeGroundItemAtCell] 的注释），所以分配动态序号（600..999）前必须排除仍在棋盘上的那些，
    // 否则新道具会把玩家眼前另一件道具瞬间挪走。
    //
    public bool HasGroundItemSeq(int itemSeq) {
        for (int i = 0, iLimit = ActiveItemCount; i < iLimit; i++) {
            if (_itemSeqAtCell[_activeItemCells[i]] == itemSeq) return true;
        }
        return false;
    }

    public int HiddenItemSeqAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return (int)(_hiddenItemSeq[CellIndex(row, col)]);
    }

    public int HiddenItemTypeAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return (int)(_hiddenItemType[CellIndex(row, col)]);
    }

    public int ItemSeqAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return _itemSeqAtCell[CellIndex(row, col)];
    }

    public int ItemTypeAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return _itemTypeAtCell[CellIndex(row, col)];
    }

    public long ItemSpawnedAt(int row, int col) {
        if (!InBounds(row, col)) return 0L;
        return _itemSpawnedAtCell[CellIndex(row, col)];
    }

    public BattleItemCategory? ItemCategoryAt(int row, int col) {
        if (!InBounds(row, col)) return null;
        var idx = CellIndex(row, col);
        if (_itemSeqAtCell[idx] < 0) return null;
        return BattleAttrCatalog.ItemCategory(_itemTypeAtCell[idx]);
    }

    public int ActiveItemCellAt(int listIndex) => _activeItemCells[listIndex];

    public int ActiveItemSeqAt(int listIndex) => _itemSeqAtCell[_activeItemCells[listIndex]];

    public int ActiveItemTypeAt(int listIndex) => _itemTypeAtCell[_activeItemCells[listIndex]];

    public long ActiveItemSpawnedAt(int listIndex) => _itemSpawnedAtCell[_activeItemCells[listIndex]];

    public int RemoveGroundItemBySeq(int itemSeq) {
        for (int i = 0, iLimit = ActiveItemCount; i < iLimit; i++) {
            var idx = _activeItemCells[i];
            if (_itemSeqAtCell[idx] == itemSeq) {
                var type = _itemTypeAtCell[idx];
                RemoveGroundItemAtIndex(idx);
                return type;
            }
        }
        return -2;
    }

    //
    // 移除地面道具，返回其 `itemType`（未命中返回 `-2`，未知类型返回 `-1`）：
    // - 若指定了非负 `itemSeq`，仅当 `(row, col)` 当前存放的正是该 `itemSeq` 时才移除
    // （对齐客户端 `S2C_Op143_EatItemResult` `0x0054BE87` / `0x0055DF75`：按 `itemSeq` 与坐标双匹配，
    // 不因旧 `itemSeq` 失效而回退误删同格新道具）；
    // - 若未指定 `itemSeq`（`null` 或 `< 0`），按 `(row, col)` 移除该格当前道具。
    //
    public int RemoveGroundItemAt(int row, int col, int? itemSeq = null) {
        if (!InBounds(row, col)) return ItemNotFound;
        var idx = CellIndex(row, col);
        var curSeq = _itemSeqAtCell[idx];
        if (curSeq < 0) return ItemNotFound;
        if (itemSeq != null && itemSeq >= 0 && curSeq != itemSeq) return ItemNotFound;
        var type = _itemTypeAtCell[idx];
        RemoveGroundItemAtIndex(idx);
        return type;
    }

    public void RemoveGroundItemAtIndex(int idx) {
        var pos = _activeItemPosInList[idx];
        if (pos >= 0) {
            var lastIdx = _activeItemCells[--ActiveItemCount];
            if (pos < ActiveItemCount) {
                _activeItemCells[pos] = lastIdx;
                _activeItemPosInList[lastIdx] = pos;
            }
            _activeItemPosInList[idx] = -1;
        }
        _itemSeqAtCell[idx] = -1;
        _itemTypeAtCell[idx] = -1;
        _itemSpawnedAtCell[idx] = 0L;
    }

    // 对齐客户端 `sub_4716A5` (`0x004716A5`)：若格上已有 `itemType == 139` 特殊道具则拒绝覆盖。
    private bool CanPlaceGroundItemAtCell(int idx) => !(_itemSeqAtCell[idx] >= 0 && _itemTypeAtCell[idx] == UnoverridableItemType);

    private bool PlaceGroundItemAtCell(int idx, int itemSeq, int itemType, long spawnedAtMs) {
        if (!CanPlaceGroundItemAtCell(idx)) return false;
        // 对齐客户端 CItemMan 单槽网格映射：同一 itemSeq 写入新格时，先移除它在旧格的记录，防止全盘出现两份
        if (_itemSeqAtCell[idx] != itemSeq) {
            RemoveGroundItemBySeq(itemSeq);
        }
        if (_activeItemPosInList[idx] < 0) {
            _activeItemPosInList[idx] = ActiveItemCount;
            _activeItemCells[ActiveItemCount++] = idx;
        }
        _itemSeqAtCell[idx] = itemSeq;
        _itemTypeAtCell[idx] = itemType;
        _itemSpawnedAtCell[idx] = spawnedAtMs;
        return true;
    }

    public void SetObstacle(int row, int col, int obstacleType) {
        if (!InBounds(row, col)) return;
        _obstacleAtCell[CellIndex(row, col)] = (short)(obstacleType);
    }

    public int ObstacleTypeAt(int row, int col) {
        if (!InBounds(row, col)) return -1;
        return (int)(_obstacleAtCell[CellIndex(row, col)]);
    }

    public int RemoveObstacle(int row, int col) {
        if (!InBounds(row, col)) return -1;
        var idx = CellIndex(row, col);
        var prev = (int)(_obstacleAtCell[idx]);
        _obstacleAtCell[idx] = -1;
        return prev;
    }

    private bool MarkRevealed(int seq) {
        if ((seq >= 0 && seq < SeqFastLimit)) {
            if (_revealedFast[seq]) return false;
            _revealedFast[seq] = true;
            return true;
        }
        var setValue = _revealedOverflow ?? new HashSet<int>().Also(it => {
        _revealedOverflow = it;
            });
        return setValue.Add(seq);
    }

    private void PutItemTypeBySeq(int seq, int type) {
        if ((seq >= 0 && seq < SeqFastLimit)) {
            _itemTypeBySeqFast[seq] = (short)(type);
        } else {
            var map = _itemTypeBySeqOverflow ?? new Dictionary<int, int>().Also(it => {
            _itemTypeBySeqOverflow = it;
                });
            map[seq] = type;
        }
    }

    private int ResolvePrecomputedItemType(int seq) {
        if ((seq >= 0 && seq < SeqFastLimit)) return (int)(_itemTypeBySeqFast[seq]);
        return _itemTypeBySeqOverflow?.GetValueOrNull(seq) ?? -1;
    }

    public const int DangerSafe = -1;

    // [removeGroundItemAt] / [removeGroundItemBySeq] / [onClientReportedGroundItem] 未命中或序号不匹配的返回值（区别于 `-1`：格上确有道具但类型未知）。
    public const int ItemNotFound = -2;

    public const long DefaultFlameWindowMs = 570L;

    public const long RemoteBombAssumedDangerMs = 500L;

    // 客户端 `sub_54CABA` / `sub_4716A5` (`0x004716A5`) 禁止被推箱/新地面道具覆盖的特殊道具类型 ID。
    public const int UnoverridableItemTypeAlt = 138;

    public const int UnoverridableItemType = 139;

    private const int SeqFastLimit = 1024;

    private const int MaxDangerBombs = 64;

    private const byte WaveNone = 0;

    private const byte WaveOpen = 1;

    private const byte WaveBlocked = 2;

    private static readonly TileKind[] _tileKinds = new[] { TileKind.Empty, TileKind.Wall, TileKind.Box, TileKind.MovableBox, TileKind.PassableHide, TileKind.BarbedWire }.ToArray();

    private static readonly byte _tileEmptyOrd = (byte)((int)TileKind.Empty);

    private static readonly byte _tileMovableBoxOrd = (byte)((int)TileKind.MovableBox);

    private static readonly int[] _dirDr = new[] { -1, 1, 0, 0 };

    private static readonly int[] _dirDc = new[] { 0, 0, -1, 1 };

    public static SimBoard FromMapTemplate(MapTemplate? template, PrecomputedMapItems? precomputedItems = null, int defaultWidth = SimConfig.DefaultBoardCols, int defaultHeight = SimConfig.DefaultBoardRows, long flameWindowMs = DefaultFlameWindowMs) {
        var precomputedItemsResolved = precomputedItems ?? PrecomputedMapItems.Empty;
        var w = template?.Width ?? defaultWidth;
        var h = template?.Height ?? defaultHeight;
        var tiles = template?.CopyInitialTileGrid() ?? Enumerable.Range(0, w * h).Select(it => InitialCellTile.Empty).ToArray();
        return new SimBoard(width: w, height: h, flameWindowMs: flameWindowMs).Apply(it => it.Reset(tiles, precomputedItemsResolved));
    }
}
