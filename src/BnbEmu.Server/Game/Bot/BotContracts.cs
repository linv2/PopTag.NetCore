// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BotContracts.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 角色移动方向（映射到 CA.exe `CBomber` 步行/骑乘/待机动作编号）：
// - 方向序号（`sub_45B831` / `sub_4618B1`）：`0=LEFT, 1=UP, 2=RIGHT, 3=DOWN`
// - 步行动作（`20..23` / `12..15`）：移动 `20 + dir`，待机 `12 + dir`
// - 骑乘动作（`4..7` / `8..11`）：移动 `4 + dir`，待机 `8 + dir`（`sub_4618B1` 要求当前态与包内 action 同在或同不在 `4..11`，否则整包丢弃）
//
// 角色移动方向（映射到 CA.exe CBomber 步行/骑乘/待机动作编号）：
// - 方向序号（sub_45B831 / sub_4618B1）：0=LEFT, 1=UP, 2=RIGHT, 3=DOWN
// - 步行动作（20..23 / 12..15）：移动 20 + dir，待机 12 + dir
// - 骑乘动作（4..7 / 8..11）：移动 4 + dir，待机 8 + dir（sub_4618B1 要求当前态与包内 action 同在或同不在 4..11，否则整包丢弃）
// 原版为带构造参数与方法的 Kotlin enum，C# 以密封类 + 静态单例等价实现（引用相等即方向相等）。
public sealed class BotMoveDirection {
    public static readonly BotMoveDirection None = new(0, 0, 0, 3, 15, 15);
    public static readonly BotMoveDirection Left = new(1, -1, 0, 0, 20, 12);
    public static readonly BotMoveDirection Up = new(2, 0, -1, 1, 21, 13);
    public static readonly BotMoveDirection Right = new(3, 1, 0, 2, 22, 14);
    public static readonly BotMoveDirection Down = new(4, 0, 1, 3, 23, 15);

    // 声明顺序即原版 ordinal，禁止重排。
    public static readonly BotMoveDirection[] Entries = { None, Left, Up, Right, Down };

    public const int RideMoveBase = 4;
    public const int RideIdleBase = 8;
    public const int WalkIdleBase = 12;
    public const int WalkMoveBase = 20;

    private BotMoveDirection(int ordinal, int dx, int dy, int dirIndex, int moveAction, int idleAction) {
        Ordinal = ordinal;
        Dx = dx;
        Dy = dy;
        DirIndex = dirIndex;
        MoveAction = moveAction;
        IdleAction = idleAction;
    }

    public int Ordinal { get; }
    public int Dx { get; }
    public int Dy { get; }
    public int DirIndex { get; }
    public int MoveAction { get; }
    public int IdleAction { get; }

    public int MoveActionFor(bool riding) =>
        this == None ? IdleActionFor(riding) : (riding ? RideMoveBase : WalkMoveBase) + DirIndex;

    public int IdleActionFor(bool riding) =>
        (riding ? RideIdleBase : WalkIdleBase) + DirIndex;

    public static bool IsRideAction(int action) => action >= 4 && action <= 11;

    public static bool IsWalkAction(int action) =>
        (action >= 12 && action <= 15) || (action >= 20 && action <= 23);

    public override string ToString() => this switch {
        _ when this == None => "NONE",
        _ when this == Left => "LEFT",
        _ when this == Up => "UP",
        _ when this == Right => "RIGHT",
        _ => "DOWN",
    };
}

//
// 零堆分配的局内只读观测视图（供在线 Bot、高速无头进化评测与 RL 特征提取共用）。
//
// - 底层直接读取仿真内核的原语数组（无 `List` 拷贝、无 `Integer` 装箱）；
// - 危险时间图 `dangerAt(row, col)` 支持懒计算（仅在被读取的帧计算一次）。
//
public interface BattleObservationView {
    long NowMs { get; }

    long ElapsedMs { get; }

    int MapId { get; }

    int SelfSlotId { get; }

    int SelfTeamId { get; }

    int BoardRows { get; }

    int BoardCols { get; }

    // 常规水泡引信时长（ms）。
    long BombFuseMs => 2_800L;

    // 单次爆炸水柱伤害持续窗口（ms）。
    long FlameWindowMs => 570L;

    // 同一槽位两次放泡最小冷却间隔（ms）。
    long MinBombCooldownMs => 350L;

    // 持续顶住可移动箱子触发推动所需蓄力时长（ms）。
    long BoxPushHoldMs => 180L;

    bool InBounds(int row, int col) => (row >= 0 && row < BoardRows)&& (col >= 0 && col < BoardCols);

    TileKind TileKindAt(int row, int col);

    // 可破坏方块当前剩余耐久（`0` 表示非可破坏格或越界；`>= 1` 表示尚需引爆次数）。
    int TileHpAt(int row, int col) => (IsDestructible(row, col) ? 1 : 0);

    // 该格地面是否为固定钉子/地刺（放泡/落泡其上立即引爆，角色可正常行走）。
    bool IsPinTileAt(int row, int col) => false;

    bool IsCellBlocked(int row, int col) => !InBounds(row, col) || !TileKindAt(row, col).Walkable();

    bool IsSolidWall(int row, int col) => TileKindAt(row, col) == TileKind.Wall;

    bool IsDestructible(int row, int col) => TileKindAt(row, col).Destructible();

    bool IsMovableBox(int row, int col) => TileKindAt(row, col) == TileKind.MovableBox;

    // 可移动箱子单格滑行动画剩余毫秒（`0` = 非滑行中或无可移动箱）。
    int BoxSlideRemainingMsAt(int row, int col) => 0;

    // 判定槽位能否将 `(boxRow, boxCol)` 处的可移动箱子沿 `dir` 推入下一格（与仿真规则一致）。
    bool CanPushMovableBox(int slotId, int boxRow, int boxCol, BotMoveDirection dir) {
        if (dir == BotMoveDirection.None || SlotCanPassBox(slotId)) return false;
        if (!InBounds(boxRow, boxCol) || !IsMovableBox(boxRow, boxCol)) return false;
        if (BoxSlideRemainingMsAt(boxRow, boxCol) > 0) return false;
        var toRow = boxRow + dir.Dy;
        var toCol = boxCol + dir.Dx;
        if (!InBounds(toRow, toCol) || !TileKindAt(toRow, toCol).Walkable()) return false;
        if (HasBombAt(toRow, toCol) || HasObstacleAt(toRow, toCol)) return false;
        var itemType = ItemTypeAt(toRow, toCol);
        if (itemType == 138 || itemType == 139) return false;
        for (int s = 0, sLimit = DomainConstants.MaxSessionSlots; s < sLimit; s++) {
            if (!SlotHasSeat(s) || !SlotIsAlive(s)) continue;
            if (SlotGridRow(s) == toRow && SlotGridCol(s) == toCol) return false;
        }
        return true;
    }

    // 当前自身能否将 `(boxRow, boxCol)` 处的可移动箱子沿 `dir` 推入下一格。
    bool SelfCanPushMovableBox(int boxRow, int boxCol, BotMoveDirection dir) => CanPushMovableBox(SelfSlotId, boxRow, boxCol, dir);

    bool IsPassableHide(int row, int col) => TileKindAt(row, col) == TileKind.PassableHide;

    bool HasBombAt(int row, int col);

    bool IsWalkableCell(int row, int col) => !IsCellBlocked(row, col) && !HasBombAt(row, col);

    // 考虑指定槽位穿箱能力（如飞艇载具）的格可通行判定（不含当前已站格内水泡特判）。
    bool IsPassableForSlot(int slotId, int row, int col) {
        if (!InBounds(row, col) || HasBombAt(row, col)) return false;
        var kind = TileKindAt(row, col);
        return kind.Walkable() || (SlotCanPassBox(slotId) && kind.Destructible());
    }

    // 逐格危险时间（ms）：`-1` 安全，`0` 当前燃烧或同帧即爆，`>0` 距最早水柱（含连锁）剩余毫秒。
    int DangerAt(int row, int col);

    // 单格当前活跃火焰距熄灭的剩余毫秒（`0` = 无活跃火焰；`> 0` = 正在燃烧）。
    int FlameRemainingMsAt(int row, int col) => 0;

    bool IsOnFlame(int row, int col) => DangerAt(row, col) == 0;

    bool IsSafeNow(int row, int col) => DangerAt(row, col) < 0;

    // 地面陷阱/障碍物类型（`-1` = 无陷阱；`>= 0` = 地雷/陷阱/香蕉皮/图钉等）。
    int ObstacleTypeAt(int row, int col) => -1;

    bool HasObstacleAt(int row, int col) => ObstacleTypeAt(row, col) >= 0;

    bool HasItemAt(int row, int col) => ItemTypeAt(row, col) >= 0;

    int ItemTypeAt(int row, int col);

    BattleItemCategory? ItemCategoryAt(int row, int col);

    // ---- 槽位零分配查询 (slotId in 0 until MAX_SESSION_SLOTS) ----
    bool SlotHasSeat(int slotId);

    int SlotTeamId(int slotId);

    bool SlotIsAlive(int slotId);

    bool SlotIsTrapped(int slotId);

    int SlotPosX(int slotId);

    int SlotPosY(int slotId);

    int SlotGridRow(int slotId);

    int SlotGridCol(int slotId);

    int SlotBombCapacity(int slotId);

    int SlotMaxBombCapacity(int slotId) => SlotBombCapacity(slotId);

    int SlotActiveBombs(int slotId);

    int SlotBombPower(int slotId);

    int SlotMaxBombPower(int slotId) => SlotBombPower(slotId);

    int SlotSpeedLevel(int slotId) => 5;

    int SlotMaxSpeedLevel(int slotId) => SlotSpeedLevel(slotId);

    long SlotSpeedPxPerSec(int slotId);

    bool SlotIsRiding(int slotId) => false;

    int SlotVehicleItemType(int slotId) => -1;

    bool SlotCanPassBox(int slotId) => false;

    bool SlotCannotEatItem(int slotId) => false;

    bool SlotCanKick(int slotId) => false;

    bool SlotCanPunch(int slotId) => false;

    bool SlotHasShield(int slotId) => false;

    int SlotNeedleCount(int slotId) => 0;

    int SlotActiveItemType(int slotId) => -1;

    ActiveItemKind SlotActiveItemKind(int slotId) => ActiveItemKind.None;

    int SlotActiveItemCount(int slotId) => 0;

    // 护盾生效剩余毫秒（`0` 表示当前未开盾或已结束）。
    long SlotShieldRemainingMs(int slotId) => 0L;

    // 是否处于弹簧鞋滞空跳跃中。
    bool SlotIsSpringJumping(int slotId) => false;

    // 弹簧鞋滞空跳跃剩余毫秒（`0` 表示未处于跳跃中）。
    long SlotSpringJumpRemainingMs(int slotId) => 0L;

    // 距下次允许投掷飞镖的冷却剩余毫秒（`0` 表示冷却已就绪）。
    long SlotDartCooldownRemainingMs(int slotId) => 0L;

    // 无敌保护剩余毫秒（含下马无敌与护盾激活窗口；`0` 表示当前不处于无敌状态）。
    long SlotInvulnRemainingMs(int slotId) => 0L;

    // 骑乘上马/下马动画硬直剩余毫秒（`0` 表示当前未处于硬直锁定中）。
    long SlotRideAnimLockRemainingMs(int slotId) => 0L;

    // 受困爆泡倒计时剩余毫秒（`0` 表示未受困或已到期）。
    long SlotTrappedRemainingMs(int slotId) => 0L;

    // 距下次允许放泡的冷却剩余毫秒（`0` 表示冷却已就绪）。
    long SlotBombCooldownRemainingMs(int slotId) => 0L;

    // 角色当前朝向（对应最近一次移动/待机方向）。
    BotMoveDirection SlotFacingDir(int slotId) => BotMoveDirection.Down;

    //
    // 计算指定槽位从 `(fromRow, fromCol)` 沿 `dir` 使用弹簧鞋可跨越的障碍格数（`1..3`，`0` 表示不可跳跃）。
    // 对齐 CA.exe `sub_4660E6`：跳过连续 1..min(3, maxCharges) 个障碍格（墙/箱/铁丝网/水泡/陷阱），
    // 落在紧随其后的首个界内空地（walkable、无泡、无陷阱）。
    //
    int ComputeSpringJumpCount(int fromRow, int fromCol, BotMoveDirection dir, int maxCharges) {
        if (dir == BotMoveDirection.None || maxCharges <= 0) return 0;
        if (!InBounds(fromRow, fromCol)) return 0;
        var limit = Math.Min(maxCharges, 3);
        for (int step = 1, stepLimit = (limit + 1); step <= stepLimit; step++) {
            var r = fromRow + dir.Dy * step;
            var c = fromCol + dir.Dx * step;
            if (!InBounds(r, c)) return 0;
            var isObstacle = !TileKindAt(r, c).Walkable() || HasBombAt(r, c) || HasObstacleAt(r, c);
            if (!isObstacle) {
                return step - 1;
            }
            if (step > limit) return 0;
        }
        return 0;
    }

    // 判定当前槽位站在当前格能否立即沿 `dir` 起跳（返回跨越格数 `1..3`，不可跳返回 `0`）。
    int SelfCanSpringJump(BotMoveDirection dir) {
        if (!SelfHasSeat || !SelfIsAlive || SelfIsTrapped || SelfIsRiding || SelfIsSpringJumping || SelfRideAnimLockRemainingMs > 0L) {
            return 0;
        }
        if (SelfActiveItemKind != ActiveItemKind.Spring || SelfActiveItemCount <= 0) return 0;
        return ComputeSpringJumpCount(SelfGridRow, SelfGridCol, dir, SelfActiveItemCount);
    }

    bool SelfHasSeat => SlotHasSeat(SelfSlotId);

    bool SelfIsAlive => SlotIsAlive(SelfSlotId);

    bool SelfIsTrapped => SlotIsTrapped(SelfSlotId);

    int SelfPosX => SlotPosX(SelfSlotId);

    int SelfPosY => SlotPosY(SelfSlotId);

    int SelfGridRow => SlotGridRow(SelfSlotId);

    int SelfGridCol => SlotGridCol(SelfSlotId);

    int SelfBombCapacity => SlotBombCapacity(SelfSlotId);

    int SelfMaxBombCapacity => SlotMaxBombCapacity(SelfSlotId);

    int SelfActiveBombs => SlotActiveBombs(SelfSlotId);

    int SelfBombPower => SlotBombPower(SelfSlotId);

    int SelfMaxBombPower => SlotMaxBombPower(SelfSlotId);

    int SelfSpeedLevel => SlotSpeedLevel(SelfSlotId);

    int SelfMaxSpeedLevel => SlotMaxSpeedLevel(SelfSlotId);

    long SelfSpeedPxPerSec => SlotSpeedPxPerSec(SelfSlotId);

    bool SelfIsRiding => SlotIsRiding(SelfSlotId);

    int SelfVehicleItemType => SlotVehicleItemType(SelfSlotId);

    bool SelfCanPassBox => SlotCanPassBox(SelfSlotId);

    bool SelfCannotEatItem => SlotCannotEatItem(SelfSlotId);

    bool SelfCanKick => SlotCanKick(SelfSlotId);

    bool SelfCanPunch => SlotCanPunch(SelfSlotId);

    bool SelfHasShield => SlotHasShield(SelfSlotId);

    int SelfNeedleCount => SlotNeedleCount(SelfSlotId);

    int SelfActiveItemType => SlotActiveItemType(SelfSlotId);

    ActiveItemKind SelfActiveItemKind => SlotActiveItemKind(SelfSlotId);

    int SelfActiveItemCount => SlotActiveItemCount(SelfSlotId);

    long SelfShieldRemainingMs => SlotShieldRemainingMs(SelfSlotId);

    bool SelfIsShieldActive => SelfShieldRemainingMs > 0L;

    bool SelfIsSpringJumping => SlotIsSpringJumping(SelfSlotId);

    long SelfSpringJumpRemainingMs => SlotSpringJumpRemainingMs(SelfSlotId);

    long SelfDartCooldownRemainingMs => SlotDartCooldownRemainingMs(SelfSlotId);

    long SelfInvulnRemainingMs => SlotInvulnRemainingMs(SelfSlotId);

    long SelfRideAnimLockRemainingMs => SlotRideAnimLockRemainingMs(SelfSlotId);

    long SelfTrappedRemainingMs => SlotTrappedRemainingMs(SelfSlotId);

    long SelfBombCooldownRemainingMs => SlotBombCooldownRemainingMs(SelfSlotId);

    BotMoveDirection SelfFacingDir => SlotFacingDir(SelfSlotId);

    bool SelfCanUseNeedleNow => SelfHasSeat &&
                SelfIsAlive &&
                SelfIsTrapped &&
                SelfActiveItemKind == ActiveItemKind.Needle &&
                SelfActiveItemCount > 0;

    bool SelfCanUseShieldNow => SelfHasSeat &&
                SelfIsAlive &&
                !SelfIsTrapped &&
                !SelfIsSpringJumping &&
                SelfRideAnimLockRemainingMs <= 0L &&
                !SelfIsShieldActive &&
                SelfActiveItemKind == ActiveItemKind.Shield &&
                SelfActiveItemCount > 0;

    bool SelfCanUseDartNow => SelfHasSeat &&
                SelfIsAlive &&
                !SelfIsTrapped &&
                !SelfIsSpringJumping &&
                SelfRideAnimLockRemainingMs <= 0L &&
                SelfDartCooldownRemainingMs <= 0L &&
                SelfActiveItemKind == ActiveItemKind.Dart &&
                SelfActiveItemCount > 0;

    bool SelfCanPlaceBombNow => SelfHasSeat &&
                SelfIsAlive &&
                !SelfIsTrapped &&
                !SelfIsSpringJumping &&
                SelfRideAnimLockRemainingMs <= 0L &&
                SelfActiveBombs < SelfBombCapacity &&
                SelfBombCooldownRemainingMs <= 0L &&
                InBounds(SelfGridRow, SelfGridCol) &&
                TileKindAt(SelfGridRow, SelfGridCol).Walkable() &&
                !HasBombAt(SelfGridRow, SelfGridCol);

    // ---- 活跃水泡零分配遍历 ----
    int BombCount { get; }

    int BombIdAt(int index);

    int BombOwnerAt(int index);

    int BombRowAt(int index);

    int BombColAt(int index);

    int BombPowerAt(int index);

    long BombRemainingMsAt(int index);

    bool BombIsRemoteAt(int index);

    bool BombIsMovingAt(int index) => false;

    long BombLandingFuseMsAt(int index) => 2_000L;

    // ---- 地面道具零分配遍历 ----
    int GroundItemCount { get; }

    int GroundItemSeqAt(int index);

    int GroundItemRowAt(int index);

    int GroundItemColAt(int index);

    int GroundItemTypeAt(int index);

    BattleItemCategory GroundItemCategoryAt(int index);
}

// AI 局内单帧意图输出。
public sealed class BotBattleIntent {
    public BotMoveDirection Move { get; }

    public bool PlaceBomb { get; }

    public bool UseActiveItem { get; }

    // 方向型主动道具（飞镖/弹簧鞋）的目标方向；`NONE` 时回退至 `move` 或角色当前朝向。

    public BotMoveDirection ActiveItemDir { get; }

    public BotBattleIntent(BotMoveDirection? move = null, bool placeBomb = false, bool useActiveItem = false, BotMoveDirection? activeItemDir = null) {
        var moveResolved = move ?? BotMoveDirection.None;
        var activeItemDirResolved = activeItemDir ?? BotMoveDirection.None;
        Move = moveResolved;
        PlaceBomb = placeBomb;
        UseActiveItem = useActiveItem;
        ActiveItemDir = activeItemDirResolved;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public BotBattleIntent Copy(BotMoveDirection? move = null, bool? placeBomb = null, bool? useActiveItem = null, BotMoveDirection? activeItemDir = null) => new BotBattleIntent(move: move ?? Move, placeBomb: placeBomb ?? PlaceBomb, useActiveItem: useActiveItem ?? UseActiveItem, activeItemDir: activeItemDir ?? ActiveItemDir);

    public override bool Equals(object? obj) => obj is BotBattleIntent other && EqualityComparer<BotMoveDirection>.Default.Equals(Move, other.Move) && EqualityComparer<bool>.Default.Equals(PlaceBomb, other.PlaceBomb) && EqualityComparer<bool>.Default.Equals(UseActiveItem, other.UseActiveItem) && EqualityComparer<BotMoveDirection>.Default.Equals(ActiveItemDir, other.ActiveItemDir);

    public override int GetHashCode() => HashCode.Combine(Move, PlaceBomb, UseActiveItem, ActiveItemDir);

    public override string ToString() => $"BotBattleIntent(move={Move}, placeBomb={PlaceBomb}, useActiveItem={UseActiveItem}, activeItemDir={ActiveItemDir})";
}

public sealed class BotRoomObservation {
    public int SelfSlotId { get; }

    public bool SelfReady { get; }

    public int SelfColor { get; }

    public int SelfBomber { get; }

    public int MapId { get; }

    public BotRoomObservation(int selfSlotId, bool selfReady, int selfColor, int selfBomber, int mapId) {
        SelfSlotId = selfSlotId;
        SelfReady = selfReady;
        SelfColor = selfColor;
        SelfBomber = selfBomber;
        MapId = mapId;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public BotRoomObservation Copy(int? selfSlotId = null, bool? selfReady = null, int? selfColor = null, int? selfBomber = null, int? mapId = null) => new BotRoomObservation(selfSlotId: selfSlotId ?? SelfSlotId, selfReady: selfReady ?? SelfReady, selfColor: selfColor ?? SelfColor, selfBomber: selfBomber ?? SelfBomber, mapId: mapId ?? MapId);

    public override bool Equals(object? obj) => obj is BotRoomObservation other && EqualityComparer<int>.Default.Equals(SelfSlotId, other.SelfSlotId) && EqualityComparer<bool>.Default.Equals(SelfReady, other.SelfReady) && EqualityComparer<int>.Default.Equals(SelfColor, other.SelfColor) && EqualityComparer<int>.Default.Equals(SelfBomber, other.SelfBomber) && EqualityComparer<int>.Default.Equals(MapId, other.MapId);

    public override int GetHashCode() => HashCode.Combine(SelfSlotId, SelfReady, SelfColor, SelfBomber, MapId);

    public override string ToString() => $"BotRoomObservation(selfSlotId={SelfSlotId}, selfReady={SelfReady}, selfColor={SelfColor}, selfBomber={SelfBomber}, mapId={MapId})";
}

public sealed class BotRoomIntent {
    public bool? Ready { get; }

    public int? Color { get; }

    public int? Bomber { get; }

    public BotRoomIntent(bool? ready = null, int? color = null, int? bomber = null) {
        Ready = ready;
        Color = color;
        Bomber = bomber;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public BotRoomIntent Copy(bool? ready = null, int? color = null, int? bomber = null) => new BotRoomIntent(ready: ready ?? Ready, color: color ?? Color, bomber: bomber ?? Bomber);

    public override bool Equals(object? obj) => obj is BotRoomIntent other && EqualityComparer<bool?>.Default.Equals(Ready, other.Ready) && EqualityComparer<int?>.Default.Equals(Color, other.Color) && EqualityComparer<int?>.Default.Equals(Bomber, other.Bomber);

    public override int GetHashCode() => HashCode.Combine(Ready, Color, Bomber);

    public override string ToString() => $"BotRoomIntent(ready={Ready}, color={Color}, bomber={Bomber})";
}

public interface BotRoomBrain {
    BotRoomIntent DecideRoom(BotRoomObservation obs) => new BotRoomIntent(ready: true);
}

// 可替换的对局阶段 AI 策略接口。
public interface BotBattleBrain {
    void Reset() {

    }

    // 零分配对局决策入口。
    BotBattleIntent DecideBattle(BattleObservationView obs);
}

// 组合大脑接口（模块化 AI 的统一替换边界）。
public interface BotBrain : BotRoomBrain, BotBattleBrain {
    string Id { get; }
}

// AI 策略工厂注册表：按字符串 ID 创建可替换大脑实例。
public static class BotBrainRegistry {
    static BotBrainRegistry() {
        Register(DefaultBrainId, () => new DummyBotBrain());
        Register(BasicBotBrain.BrainId, () => new BasicBotBrain());
        Register(TacticalBotBrain.BrainId, () => new TacticalBotBrain());
    }

    public const string DefaultBrainId = "dummy";

    private static readonly ConcurrentDictionary<string, Func<BotBrain>> _factories = new ConcurrentDictionary<string, Func<BotBrain>>();

    public static void Register(string id, Func<BotBrain> factory) {
        _factories[id.ToLowerInvariant()] = factory;
    }

    public static BotBrain Create(string id = DefaultBrainId) {
        var factory = (_factories.GetValueOrDefault(id.ToLowerInvariant()) ?? throw new ArgumentException($"Unknown bot brain '{id}', available: {RegisteredIds().OrderBy(x => x).ToList()}"));
        return factory();
    }

    public static bool Exists(string id) => _factories.ContainsKey(id.ToLowerInvariant());

    public static IReadOnlySet<string> RegisteredIds() => _factories.Keys.ToHashSet();
}

//
// 单机版虚拟 Bot 档案工厂（纯内存，不落盘，userId 号段 900001..900099）。
//
// 保证不同槽位的 userId 低 8 位唯一，避免 UDP 校验头 `(sessionKey & 0xFF) ^ (userId & 0xFF)` 冲突。
//
public static class BotCatalog {
    public const int BaseBotUserId = 900_000;

    private static readonly int[] _defaultBombers = new[] { (int)CharacterType.Dao, (int)CharacterType.Diz, (int)CharacterType.Moss, (int)CharacterType.Melvin, (int)CharacterType.Marid, (int)CharacterType.Boz, (int)CharacterType.Ike };

    public static PlayerProfile CreateProfile(int slotIndex, int? bomber = null, string? name = null, int level = 5) {
        var idx = Math.Clamp(slotIndex, 0, 99);
        var userId = BaseBotUserId + idx + 1;
        var charName = SimScopeHelpers.TakeIfOrNull(name, it => !string.IsNullOrWhiteSpace(it)) ?? $"Bot{idx + 1}";
        var chosenBomber = bomber ?? _defaultBombers[idx % _defaultBombers.Length];
        return new PlayerProfile(userId: userId, username: charName.ToLowerInvariant(), charName: charName, level: Math.Max(level, 1), bomber: chosenBomber);
    }
}
