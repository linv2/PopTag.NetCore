// 移植自 BnbEmu main/kotlin/bnbemu/server/sim/SimTypes.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;

namespace BnbEmu.Server.Game.Sim;

//
// 纯确定性战斗仿真参数（零 Netty / 协议 / 墙钟依赖）。
//
// 在线模式由 [bnbemu.server.BattleConfig] 映射生成；无头进化评测与 RL 可自由调节引信、超时与结算缓冲。
//
public sealed class SimConfig {
    // 水泡引信时长（ms）。

    public long BombFuseMs { get; }

    // 水柱伤害持续窗口（ms，对齐客户端 Fire00 19 帧 ≈ 570ms）。

    public long FlameWindowMs { get; }

    //
    // 角色被水泡困住后超时自动阵亡时长（ms）。
    // 对齐 CA.exe `m_goBubble.counter`：30ms/帧（`sub_55ADDD`），`counter > 150` 开始变白（`sub_45CF30`），
    // `counter >= 200` 爆泡死亡（`sub_54E4EC`，叠加 `"Bomb/Bubble"` 起手动画帧约 6.5~7.0s）。
    //

    public long TrappedTimeoutMs { get; }

    // 骑乘上马动画硬直时长（ms，对齐 CA.exe `sub_460990` `m_nShipRideCount = 15` 帧 × 30ms；期间角色禁止移动/放泡，客户端亦拦截 UDP Move）。

    public long MountLockMs { get; }

    // 骑乘受击下马后的短暂无敌时长（ms，对齐 CA.exe `m_nShipRideCount = -50` 帧 × 30ms）。

    public long DismountInvulnMs { get; }

    // 骑乘受击下马动画硬直时长（ms，对齐 CA.exe `sub_460A4A` `m_nShipRideCount = -50` 帧 × 30ms；期间角色禁止移动/放泡，客户端亦拦截 UDP Move）。

    public long DismountLockMs { get; }

    // 同一槽位两次放泡的最小冷却间隔（ms）。

    public long MinBombCooldownMs { get; }

    // 同一槽位两次投掷飞镖的最小冷却间隔（ms，对齐 CA.exe `sub_53961A` 200ms 队列节流）。

    public long DartCooldownMs { get; }

    // 持续顶住可移动箱子触发推动的蓄力时长（ms，对齐 CA.exe `sub_5393C2` 6 帧 × 30ms = 180ms）。

    public long BoxPushHoldMs { get; }

    // 可移动箱子单格滑行动画时长（ms，对齐 CA.exe `CGOTileMovableBox::Update` `sub_4770DE` 4px/帧 × 10 帧 = 300ms）。

    public long BoxSlideMs { get; }

    // 飞/踢水泡落地后的续命引信（ms）。

    public long DefaultLandingFuseMs { get; }

    //
    // 发射型水泡（坦克炮泡）的「落地激活」延时（ms）：
    // 飞行动画播完后切为已激活（`state=1`），并继续沿用总引信剩余时长。
    //

    public long LaunchedBombActivationDelayMs { get; }

    // 对局超时上限（ms，<= 0 表示不超时）。

    public long MatchTimeoutMs { get; }

    // 终局结算缓冲期（ms；0 表示命中终局条件当帧立即完成结算，无头推荐 0）。

    public long GameOverDelayMs { get; }

    // 是否启用服务端连锁引爆（在线与无头仿真均开启以匹配客户端真实水柱连锁行为）。

    public bool EnableChainDetonation { get; }

    // 是否由仿真内核自动执行阵营胜负判定（怪物模式等由外层接管胜负时置 false）。

    public bool EnableAutoOutcome { get; }

    // 是否启用“角色阵亡时将本局吃过的道具爆回棋盘”（对齐 CA.exe `sub_65EBF1` + `S2C op 146 state=4`）。

    public bool EnableDeathItemDrop { get; }

    // 阵亡时每件已吃道具爆落的百分比概率（`0..100`；EN `ItemAttr.bin` 默认 `60`）。

    public int DeathDropPercent { get; }

    public SimConfig(long bombFuseMs = 2_800L, long flameWindowMs = 570L, long trappedTimeoutMs = DefaultTrappedTimeoutMs, long mountLockMs = DefaultMountLockMs, long dismountInvulnMs = 1_500L, long dismountLockMs = DefaultDismountLockMs, long minBombCooldownMs = 350L, long dartCooldownMs = DefaultDartCooldownMs, long boxPushHoldMs = DefaultBoxPushHoldMs, long boxSlideMs = DefaultBoxSlideMs, long defaultLandingFuseMs = 2_000L, long launchedBombActivationDelayMs = DefaultLaunchedBombActivationDelayMs, long matchTimeoutMs = DefaultMatchTimeoutMs, long gameOverDelayMs = 0L, bool enableChainDetonation = true, bool enableAutoOutcome = true, bool enableDeathItemDrop = true, int deathDropPercent = DefaultDeathDropPercent) {
        BombFuseMs = bombFuseMs;
        FlameWindowMs = flameWindowMs;
        TrappedTimeoutMs = trappedTimeoutMs;
        MountLockMs = mountLockMs;
        DismountInvulnMs = dismountInvulnMs;
        DismountLockMs = dismountLockMs;
        MinBombCooldownMs = minBombCooldownMs;
        DartCooldownMs = dartCooldownMs;
        BoxPushHoldMs = boxPushHoldMs;
        BoxSlideMs = boxSlideMs;
        DefaultLandingFuseMs = defaultLandingFuseMs;
        LaunchedBombActivationDelayMs = launchedBombActivationDelayMs;
        MatchTimeoutMs = matchTimeoutMs;
        GameOverDelayMs = gameOverDelayMs;
        EnableChainDetonation = enableChainDetonation;
        EnableAutoOutcome = enableAutoOutcome;
        EnableDeathItemDrop = enableDeathItemDrop;
        DeathDropPercent = deathDropPercent;
    }

    public const long ClientTickMs = 30L;

    public const long DefaultTickMs = ClientTickMs;

    public const long DefaultMatchTimeoutMs = 180_000L;

    public const long DefaultTrappedTimeoutMs = 7_000L;

    public const long DefaultMountLockMs = 450L;

    public const long DefaultDismountLockMs = 1_500L;

    public const long DefaultDartCooldownMs = 250L;

    public const long DefaultShieldDurationMs = BattleAttrCatalog.DefaultShieldDurationMs;

    public const long DefaultShieldFlashMs = BattleAttrCatalog.DefaultShieldFlashMs;

    public const long DefaultBoxPushHoldMs = 180L;

    public const long DefaultBoxSlideMs = 300L;

    public const long DefaultLaunchedBombActivationDelayMs = 500L;

    public const int DefaultDeathDropPercent = BattleAttrCatalog.DefaultDeathDropPercentFallback;

    public const int CellPx = 40;

    public const int DefaultBoardCols = 15;

    public const int DefaultBoardRows = 13;

    public const int TouchRadiusPx = 32;

    public const int MaxSubstepPx = 16;

    public const int MinPosX = 0;

    public const int MinPosY = CellPx - 1;

    //
    // 服务端单调递增水泡 ID 区间（`1000..0x5FFF`，含端点）：
    // 全量玩家（op 106）与 Bot 放泡统一在此分配，与 `600..999` 炮台泡、`0x6000..0x7FFF` 怪物泡彻底隔离。
    //
    public const int ServerBombIdFirst = 1000;

    public const int ServerBombIdLast = 0x5FFF;

    public static int PixelToGridCol(int posX, int cols = DefaultBoardCols) => Math.Clamp(((posX + CellPx / 2) / CellPx), 0, cols - 1);

    public static int PixelToGridRow(int posY, int rows = DefaultBoardRows) => Math.Clamp(((posY - (CellPx / 2 - 1)) / CellPx), 0, rows - 1);

    // 地图模板缺失时的兜底格对齐像素坐标（对应 CA.exe `(40 * col, 40 * row + 39)`）。
    public static (int, int) DefaultSpawnPixel(int slotId) {
        var cell = ((slotId & 7) switch { 0 => (1, 1), 1 => (1, 13), 2 => (11, 1), 3 => (11, 13), 4 => (1, 7), 5 => (11, 7), 6 => (6, 1), _ => (6, 13) });
        return ((cell.Item2 * CellPx), (cell.Item1 * CellPx + CellPx - 1));
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public SimConfig Copy(long? bombFuseMs = null, long? flameWindowMs = null, long? trappedTimeoutMs = null, long? mountLockMs = null, long? dismountInvulnMs = null, long? dismountLockMs = null, long? minBombCooldownMs = null, long? dartCooldownMs = null, long? boxPushHoldMs = null, long? boxSlideMs = null, long? defaultLandingFuseMs = null, long? launchedBombActivationDelayMs = null, long? matchTimeoutMs = null, long? gameOverDelayMs = null, bool? enableChainDetonation = null, bool? enableAutoOutcome = null, bool? enableDeathItemDrop = null, int? deathDropPercent = null) => new SimConfig(bombFuseMs: bombFuseMs ?? BombFuseMs, flameWindowMs: flameWindowMs ?? FlameWindowMs, trappedTimeoutMs: trappedTimeoutMs ?? TrappedTimeoutMs, mountLockMs: mountLockMs ?? MountLockMs, dismountInvulnMs: dismountInvulnMs ?? DismountInvulnMs, dismountLockMs: dismountLockMs ?? DismountLockMs, minBombCooldownMs: minBombCooldownMs ?? MinBombCooldownMs, dartCooldownMs: dartCooldownMs ?? DartCooldownMs, boxPushHoldMs: boxPushHoldMs ?? BoxPushHoldMs, boxSlideMs: boxSlideMs ?? BoxSlideMs, defaultLandingFuseMs: defaultLandingFuseMs ?? DefaultLandingFuseMs, launchedBombActivationDelayMs: launchedBombActivationDelayMs ?? LaunchedBombActivationDelayMs, matchTimeoutMs: matchTimeoutMs ?? MatchTimeoutMs, gameOverDelayMs: gameOverDelayMs ?? GameOverDelayMs, enableChainDetonation: enableChainDetonation ?? EnableChainDetonation, enableAutoOutcome: enableAutoOutcome ?? EnableAutoOutcome, enableDeathItemDrop: enableDeathItemDrop ?? EnableDeathItemDrop, deathDropPercent: deathDropPercent ?? DeathDropPercent);

    public override bool Equals(object? obj) => obj is SimConfig other && EqualityComparer<long>.Default.Equals(BombFuseMs, other.BombFuseMs) && EqualityComparer<long>.Default.Equals(FlameWindowMs, other.FlameWindowMs) && EqualityComparer<long>.Default.Equals(TrappedTimeoutMs, other.TrappedTimeoutMs) && EqualityComparer<long>.Default.Equals(MountLockMs, other.MountLockMs) && EqualityComparer<long>.Default.Equals(DismountInvulnMs, other.DismountInvulnMs) && EqualityComparer<long>.Default.Equals(DismountLockMs, other.DismountLockMs) && EqualityComparer<long>.Default.Equals(MinBombCooldownMs, other.MinBombCooldownMs) && EqualityComparer<long>.Default.Equals(DartCooldownMs, other.DartCooldownMs) && EqualityComparer<long>.Default.Equals(BoxPushHoldMs, other.BoxPushHoldMs) && EqualityComparer<long>.Default.Equals(BoxSlideMs, other.BoxSlideMs) && EqualityComparer<long>.Default.Equals(DefaultLandingFuseMs, other.DefaultLandingFuseMs) && EqualityComparer<long>.Default.Equals(LaunchedBombActivationDelayMs, other.LaunchedBombActivationDelayMs) && EqualityComparer<long>.Default.Equals(MatchTimeoutMs, other.MatchTimeoutMs) && EqualityComparer<long>.Default.Equals(GameOverDelayMs, other.GameOverDelayMs) && EqualityComparer<bool>.Default.Equals(EnableChainDetonation, other.EnableChainDetonation) && EqualityComparer<bool>.Default.Equals(EnableAutoOutcome, other.EnableAutoOutcome) && EqualityComparer<bool>.Default.Equals(EnableDeathItemDrop, other.EnableDeathItemDrop) && EqualityComparer<int>.Default.Equals(DeathDropPercent, other.DeathDropPercent);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(BombFuseMs);
            hash.Add(FlameWindowMs);
            hash.Add(TrappedTimeoutMs);
            hash.Add(MountLockMs);
            hash.Add(DismountInvulnMs);
            hash.Add(DismountLockMs);
            hash.Add(MinBombCooldownMs);
            hash.Add(DartCooldownMs);
            hash.Add(BoxPushHoldMs);
            hash.Add(BoxSlideMs);
            hash.Add(DefaultLandingFuseMs);
            hash.Add(LaunchedBombActivationDelayMs);
            hash.Add(MatchTimeoutMs);
            hash.Add(GameOverDelayMs);
            hash.Add(EnableChainDetonation);
            hash.Add(EnableAutoOutcome);
            hash.Add(EnableDeathItemDrop);
            hash.Add(DeathDropPercent);
            return hash.ToHashCode();
        }

    public override string ToString() => $"SimConfig(bombFuseMs={BombFuseMs}, flameWindowMs={FlameWindowMs}, trappedTimeoutMs={TrappedTimeoutMs}, mountLockMs={MountLockMs}, dismountInvulnMs={DismountInvulnMs}, dismountLockMs={DismountLockMs}, minBombCooldownMs={MinBombCooldownMs}, dartCooldownMs={DartCooldownMs}, boxPushHoldMs={BoxPushHoldMs}, boxSlideMs={BoxSlideMs}, defaultLandingFuseMs={DefaultLandingFuseMs}, launchedBombActivationDelayMs={LaunchedBombActivationDelayMs}, matchTimeoutMs={MatchTimeoutMs}, gameOverDelayMs={GameOverDelayMs}, enableChainDetonation={EnableChainDetonation}, enableAutoOutcome={EnableAutoOutcome}, enableDeathItemDrop={EnableDeathItemDrop}, deathDropPercent={DeathDropPercent})";
}

// 单个槽位的开局规格描述。
public sealed class SimSlotSpec {
    public int SlotId { get; }

    public int TeamId { get; }

    public int BomberId { get; }

    // true = 由仿真内核执行物理移动/踩火/拾取/放泡；false = 外部驱动（如真人客户端 UDP/TCP 上报）。

    public bool IsSimulated { get; }

    public int SpawnPosX { get; }

    public int SpawnPosY { get; }

    public SimSlotSpec(int slotId, int teamId, int bomberId = 0, bool isSimulated = true, int spawnPosX = -1, int spawnPosY = -1) {
        SlotId = slotId;
        TeamId = teamId;
        BomberId = bomberId;
        IsSimulated = isSimulated;
        SpawnPosX = spawnPosX;
        SpawnPosY = spawnPosY;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public SimSlotSpec Copy(int? slotId = null, int? teamId = null, int? bomberId = null, bool? isSimulated = null, int? spawnPosX = null, int? spawnPosY = null) => new SimSlotSpec(slotId: slotId ?? SlotId, teamId: teamId ?? TeamId, bomberId: bomberId ?? BomberId, isSimulated: isSimulated ?? IsSimulated, spawnPosX: spawnPosX ?? SpawnPosX, spawnPosY: spawnPosY ?? SpawnPosY);

    public override bool Equals(object? obj) => obj is SimSlotSpec other && EqualityComparer<int>.Default.Equals(SlotId, other.SlotId) && EqualityComparer<int>.Default.Equals(TeamId, other.TeamId) && EqualityComparer<int>.Default.Equals(BomberId, other.BomberId) && EqualityComparer<bool>.Default.Equals(IsSimulated, other.IsSimulated) && EqualityComparer<int>.Default.Equals(SpawnPosX, other.SpawnPosX) && EqualityComparer<int>.Default.Equals(SpawnPosY, other.SpawnPosY);

    public override int GetHashCode() => HashCode.Combine(SlotId, TeamId, BomberId, IsSimulated, SpawnPosX, SpawnPosY);

    public override string ToString() => $"SimSlotSpec(slotId={SlotId}, teamId={TeamId}, bomberId={BomberId}, isSimulated={IsSimulated}, spawnPosX={SpawnPosX}, spawnPosY={SpawnPosY})";
}

// 纯仿真终局结果（原版 sealed interface + data class TeamWin + data object Draw）。
public interface SimMatchOutcome {
    // 某队获胜。
    sealed class TeamWin : SimMatchOutcome {
        public TeamWin(int teamId) {
            TeamId = teamId;
        }

        public int TeamId { get; }

        public override bool Equals(object? obj) => obj is TeamWin other && TeamId == other.TeamId;

        public override int GetHashCode() => HashCode.Combine(TeamId);

        public override string ToString() => $"TeamWin(teamId={TeamId})";
    }

    // 平局单例类型。
    sealed class DrawOutcome : SimMatchOutcome {
        internal DrawOutcome() {
        }

        public override string ToString() => "Draw";
    }

    // 平局（单例，与原版 data object Draw 对应）。
    static readonly SimMatchOutcome Draw = new DrawOutcome();
}

// 仿真生命周期阶段。
// 仿真生命周期阶段。
public enum SimPhase {
    Running,
    PendingResult,
    Finished,
}

// 单个槽位在局内的实时成长属性（开局由 `BomberAttr` 初始化，吃道具实时更新）。
public sealed class ActorBattleStats {
    public int BombCapacity { get; set; }

    public int MaxBombCapacity { get; }

    public int BombPower { get; set; }

    public int MaxBombPower { get; }

    public int SpeedLevel { get; set; }

    public int MaxSpeedLevel { get; }

    public bool CanKick { get; set; }

    public bool CanPunch { get; set; }

    // 单口袋主动道具 `ItemAttr` 下标（`-1` 表示口袋空；对齐 CA.exe `CBomber+8196`）。

    public int ActiveItemType { get; set; }

    // 单口袋主动道具剩余使用次数（对齐 CA.exe `CBomber+8208`：`d2` = 飞镖3/弹簧3/盾2/针1）。

    public int ActiveItemCount { get; set; }

    public int VehicleItemType { get; set; }

    public ActorBattleStats(int bombCapacity, int maxBombCapacity, int bombPower, int maxBombPower, int speedLevel, int maxSpeedLevel, bool canKick = false, bool canPunch = false, int activeItemType = -1, int activeItemCount = 0, int vehicleItemType = -1) {
        BombCapacity = bombCapacity;
        MaxBombCapacity = maxBombCapacity;
        BombPower = bombPower;
        MaxBombPower = maxBombPower;
        SpeedLevel = speedLevel;
        MaxSpeedLevel = maxSpeedLevel;
        CanKick = canKick;
        CanPunch = canPunch;
        ActiveItemType = activeItemType;
        ActiveItemCount = activeItemCount;
        VehicleItemType = vehicleItemType;
    }

    public ActiveItemKind ActiveItemKind => (ActiveItemType >= 0 && ActiveItemCount > 0 ? BattleAttrCatalog.ActiveItemKindOf(ActiveItemType) : ActiveItemKind.None);

    public bool HasShield => ActiveItemKind == ActiveItemKind.Shield && ActiveItemCount > 0;

    public int NeedleCount => (ActiveItemKind == ActiveItemKind.Needle ? ActiveItemCount : 0);

    public int DartCount => (ActiveItemKind == ActiveItemKind.Dart ? ActiveItemCount : 0);

    public int SpringCount => (ActiveItemKind == ActiveItemKind.Spring ? ActiveItemCount : 0);

    public int ShieldCount => (ActiveItemKind == ActiveItemKind.Shield ? ActiveItemCount : 0);

    public bool IsRiding => VehicleItemType >= 0;

    public ShipSpec? ActiveShipSpec => (VehicleItemType >= 0 ? BattleAttrCatalog.ShipSpecForItem(VehicleItemType) : null);

    public int EffectiveSpeedLevel => ActiveShipSpec?.SpeedLevel ?? SpeedLevel;

    public long SpeedPxPerSec => BattleAttrCatalog.SpeedLevelToPxPerSec(EffectiveSpeedLevel);

    public bool CanPassBox => ActiveShipSpec?.CanPassBox ?? false;

    public bool CannotEatItem => ActiveShipSpec?.CannotEatItem ?? false;

    public void SetActiveItem(int itemType, int count) {
        if (itemType >= 0 && count > 0) {
            ActiveItemType = itemType;
            ActiveItemCount = count;
        } else {
            ClearActiveItem();
        }
    }

    public bool ConsumeActiveItem(int amount = 1) {
        if (amount <= 0 || ActiveItemType < 0 || ActiveItemCount < amount) return false;
        ActiveItemCount -= amount;
        if (ActiveItemCount <= 0) ClearActiveItem();
        return true;
    }

    public void ClearActiveItem() {
        ActiveItemType = -1;
        ActiveItemCount = 0;
    }

    public void ResetFromBase(BomberBaseStats baseStats) {
        BombCapacity = baseStats.InitBomb;
        BombPower = baseStats.InitPower;
        SpeedLevel = baseStats.InitSpeed;
        CanKick = false;
        CanPunch = false;
        ClearActiveItem();
        VehicleItemType = -1;
    }

    public void ApplyItem(int itemType) {
        if (itemType < 0) return;
        var spec = BattleAttrCatalog.ItemSpec(itemType);
        // 对齐 CA.exe sub_66064D + C2S_Op154_Action0 (0x0046133A)：
        // 凡 ItemAttr.d2 (pocketCount) > 0 的主动道具均覆盖单口袋槽并置次数为 d2。
        if (spec != null && spec.PocketCount > 0) {
            SetActiveItem(itemType, spec.PocketCount);
            return;
        }
        var whenSubject = spec?.Category ?? BattleItemCategory.Other;
        if (whenSubject == BattleItemCategory.Bomb) {
            BombCapacity = Math.Min((BombCapacity + 1), MaxBombCapacity);
        }
        else if (whenSubject == BattleItemCategory.Power) {
            BombPower = Math.Min((BombPower + 1), MaxBombPower);
        }
        else if (whenSubject == BattleItemCategory.MaxPower) {
            BombPower = MaxBombPower;
        }
        else if (whenSubject == BattleItemCategory.Speed) {
            SpeedLevel = Math.Min((SpeedLevel + 1), MaxSpeedLevel);
        }
        else if (whenSubject == BattleItemCategory.MaxSpeed) {
            SpeedLevel = MaxSpeedLevel;
        }
        else if (whenSubject == BattleItemCategory.Kick) {
            CanKick = true;
        }
        else if (whenSubject == BattleItemCategory.Punch) {
            CanPunch = true;
        }
        else if (whenSubject == BattleItemCategory.Superman) {
            BombCapacity = MaxBombCapacity;
            BombPower = MaxBombPower;
            SpeedLevel = MaxSpeedLevel;
        }
        else if (whenSubject == BattleItemCategory.Vehicle) {
            VehicleItemType = itemType;
        }
        else if ((whenSubject == BattleItemCategory.Needle) || (whenSubject == BattleItemCategory.Shield) || (whenSubject == BattleItemCategory.Dart) || (whenSubject == BattleItemCategory.Spring) || (whenSubject == BattleItemCategory.Lucci) || (whenSubject == BattleItemCategory.Special) || (whenSubject == BattleItemCategory.Other)) {
            ;
        }
    }

    public static ActorBattleStats FromBase(BomberBaseStats? baseStats = null) {
        var baseStatsResolved = baseStats ?? BomberBaseStats.Default;
        return new ActorBattleStats(bombCapacity: baseStatsResolved.InitBomb, maxBombCapacity: baseStatsResolved.MaxBomb, bombPower: baseStatsResolved.InitPower, maxBombPower: baseStatsResolved.MaxPower, speedLevel: baseStatsResolved.InitSpeed, maxSpeedLevel: baseStatsResolved.MaxSpeed);
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public ActorBattleStats Copy(int? bombCapacity = null, int? maxBombCapacity = null, int? bombPower = null, int? maxBombPower = null, int? speedLevel = null, int? maxSpeedLevel = null, bool? canKick = null, bool? canPunch = null, int? activeItemType = null, int? activeItemCount = null, int? vehicleItemType = null) => new ActorBattleStats(bombCapacity: bombCapacity ?? BombCapacity, maxBombCapacity: maxBombCapacity ?? MaxBombCapacity, bombPower: bombPower ?? BombPower, maxBombPower: maxBombPower ?? MaxBombPower, speedLevel: speedLevel ?? SpeedLevel, maxSpeedLevel: maxSpeedLevel ?? MaxSpeedLevel, canKick: canKick ?? CanKick, canPunch: canPunch ?? CanPunch, activeItemType: activeItemType ?? ActiveItemType, activeItemCount: activeItemCount ?? ActiveItemCount, vehicleItemType: vehicleItemType ?? VehicleItemType);

    public override bool Equals(object? obj) => obj is ActorBattleStats other && EqualityComparer<int>.Default.Equals(BombCapacity, other.BombCapacity) && EqualityComparer<int>.Default.Equals(MaxBombCapacity, other.MaxBombCapacity) && EqualityComparer<int>.Default.Equals(BombPower, other.BombPower) && EqualityComparer<int>.Default.Equals(MaxBombPower, other.MaxBombPower) && EqualityComparer<int>.Default.Equals(SpeedLevel, other.SpeedLevel) && EqualityComparer<int>.Default.Equals(MaxSpeedLevel, other.MaxSpeedLevel) && EqualityComparer<bool>.Default.Equals(CanKick, other.CanKick) && EqualityComparer<bool>.Default.Equals(CanPunch, other.CanPunch) && EqualityComparer<int>.Default.Equals(ActiveItemType, other.ActiveItemType) && EqualityComparer<int>.Default.Equals(ActiveItemCount, other.ActiveItemCount) && EqualityComparer<int>.Default.Equals(VehicleItemType, other.VehicleItemType);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(BombCapacity);
            hash.Add(MaxBombCapacity);
            hash.Add(BombPower);
            hash.Add(MaxBombPower);
            hash.Add(SpeedLevel);
            hash.Add(MaxSpeedLevel);
            hash.Add(CanKick);
            hash.Add(CanPunch);
            hash.Add(ActiveItemType);
            hash.Add(ActiveItemCount);
            hash.Add(VehicleItemType);
            return hash.ToHashCode();
        }

    public override string ToString() => $"ActorBattleStats(bombCapacity={BombCapacity}, maxBombCapacity={MaxBombCapacity}, bombPower={BombPower}, maxBombPower={MaxBombPower}, speedLevel={SpeedLevel}, maxSpeedLevel={MaxSpeedLevel}, canKick={CanKick}, canPunch={CanPunch}, activeItemType={ActiveItemType}, activeItemCount={ActiveItemCount}, vehicleItemType={VehicleItemType})";
}

// 单个槽位阵亡时爆回棋盘的道具条目。
public sealed class SimDeathDropEntry {
    public int ItemSeq { get; }

    public int ItemType { get; }

    public int Row { get; }

    public int Col { get; }

    public SimDeathDropEntry(int itemSeq, int itemType, int row, int col) {
        ItemSeq = itemSeq;
        ItemType = itemType;
        Row = row;
        Col = col;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public SimDeathDropEntry Copy(int? itemSeq = null, int? itemType = null, int? row = null, int? col = null) => new SimDeathDropEntry(itemSeq: itemSeq ?? ItemSeq, itemType: itemType ?? ItemType, row: row ?? Row, col: col ?? Col);

    public override bool Equals(object? obj) => obj is SimDeathDropEntry other && EqualityComparer<int>.Default.Equals(ItemSeq, other.ItemSeq) && EqualityComparer<int>.Default.Equals(ItemType, other.ItemType) && EqualityComparer<int>.Default.Equals(Row, other.Row) && EqualityComparer<int>.Default.Equals(Col, other.Col);

    public override int GetHashCode() => HashCode.Combine(ItemSeq, ItemType, Row, Col);

    public override string ToString() => $"SimDeathDropEntry(itemSeq={ItemSeq}, itemType={ItemType}, row={Row}, col={Col})";
}

public sealed class SimSlotState {
    public int SlotId { get; }

    public SimSlotState(int slotId) {
        SlotId = slotId;
        HasSeat = false;
        IsSimulated = false;
        TeamId = 0;
        BomberId = 0;
        IsAlive = false;
        IsTrapped = false;
        TrappedUntilMs = 0L;
        DismountInvulnUntilMs = 0L;
        RideAnimLockUntilMs = 0L;
        ShieldUntilMs = 0L;
        ShieldFlashMs = SimConfig.DefaultShieldFlashMs;
        ShieldHitTriggered = false;
        SpringJumpUntilMs = 0L;
        SpringDstRow = -1;
        SpringDstCol = -1;
        SpringDir = BotMoveDirection.None;
        LastDartAtMs = long.MinValue / 4;
        PosX = 0;
        PosY = 0;
        GridRow = 0;
        GridCol = 0;
        Action = BotMoveDirection.Down.IdleAction;
        LastMoveDir = BotMoveDirection.Down;
        MoveRemainderSubPx = 0L;
        PushTargetCell = -1;
        PushDir = BotMoveDirection.None;
        PushHoldMs = 0L;
        LastBombAtMs = long.MinValue / 4;
        Stats = ActorBattleStats.FromBase();
        IntentMove = BotMoveDirection.None;
        IntentPlaceBomb = false;
        IntentUseActiveItem = false;
        IntentActiveItemDir = BotMoveDirection.None;
        EatenItemSeqs = new int[MaxEatenItemsPerSlot];
        EatenItemTypes = new int[MaxEatenItemsPerSlot];
        EatenItemCount = 0;
        DeathDropSeqs = new int[MaxEatenItemsPerSlot];
        DeathDropTypes = new int[MaxEatenItemsPerSlot];
        DeathDropRows = new int[MaxEatenItemsPerSlot];
        DeathDropCols = new int[MaxEatenItemsPerSlot];
        DeathDropCount = 0;
    }

    public bool HasSeat { get; set; }

    public bool IsSimulated { get; set; }

    public int TeamId { get; set; }

    public int BomberId { get; set; }

    public bool IsAlive { get; set; }

    public bool IsTrapped { get; set; }

    public long TrappedUntilMs { get; set; }

    public long DismountInvulnUntilMs { get; set; }

    // 上马 (`+15` 帧) / 下马 (`-50` 帧) 动画硬直截止时刻（ms，期间禁止移动、放泡及发 UDP Move）。
    public long RideAnimLockUntilMs { get; set; }

    // 护盾生效截止时刻（ms；`nowMs < shieldUntilMs` 时免疫火焰与触碰伤害）。
    public long ShieldUntilMs { get; set; }

    // 当前激活护盾的受击闪烁剩余阈值（ms，默认 1000ms）。
    public long ShieldFlashMs { get; set; }

    // 本次护盾是否已触发过一次受击缩盾/闪烁（避免同护盾在火焰窗口内重复广播 op 146 state=10）。
    public bool ShieldHitTriggered { get; set; }

    // 弹簧鞋空中跳跃截止时刻（ms；`springDstRow >= 0 && nowMs < springJumpUntilMs` 为跳跃滞空态）。
    public long SpringJumpUntilMs { get; set; }

    public int SpringDstRow { get; set; }

    public int SpringDstCol { get; set; }

    public BotMoveDirection SpringDir { get; set; }

    // 最近一次投掷飞镖时刻（ms）。
    public long LastDartAtMs { get; set; }

    public int PosX { get; set; }

    public int PosY { get; set; }

    public int GridRow { get; set; }

    public int GridCol { get; set; }

    public int Action { get; set; }

    public BotMoveDirection LastMoveDir { get; set; }

    // 亚像素步进余数（分母为 [SimConfig.CLIENT_TICK_MS] = 30ms：`effectiveSpeedLevel * dtMs % 30`）。
    public long MoveRemainderSubPx { get; set; }

    // 当前正在蓄力推动的可移动箱子格下标（`-1` 表示未在推箱）。
    public int PushTargetCell { get; set; }

    // 当前正在蓄力推动的方向。
    public BotMoveDirection PushDir { get; set; }

    // 已连续顶住该箱子的累计蓄力时长（ms）。
    public long PushHoldMs { get; set; }

    public long LastBombAtMs { get; set; }

    public ActorBattleStats Stats { get; set; }

    public bool IsRiding => Stats.IsRiding;

    public int VehicleItemType => Stats.VehicleItemType;

    public bool IsRideAnimLocked(long nowMs) => nowMs < RideAnimLockUntilMs;

    public bool IsShieldActive(long nowMs) => nowMs < ShieldUntilMs;

    public bool IsSpringJumping(long nowMs) => SpringDstRow >= 0 && nowMs < SpringJumpUntilMs;

    public bool HasPendingSpringLanding() => SpringDstRow >= 0;

    // 本帧待执行的意图（无分配写入）。
    public BotMoveDirection IntentMove { get; set; }

    public bool IntentPlaceBomb { get; set; }

    public bool IntentUseActiveItem { get; set; }

    public BotMoveDirection IntentActiveItemDir { get; set; }

    // 本局吃过的可爆落道具记录（定长原语数组，零堆分配，对齐 CItemMan owner == slotId 语义）。
    public int[] EatenItemSeqs { get; }

    public int[] EatenItemTypes { get; }

    public int EatenItemCount { get; set; }

    // 最近一次阵亡产生的爆落条目缓冲（由 [BattleSimulation.killActor] 写入、在线广播层读取）。
    public int[] DeathDropSeqs { get; }

    public int[] DeathDropTypes { get; }

    public int[] DeathDropRows { get; }

    public int[] DeathDropCols { get; }

    public int DeathDropCount { get; set; }

    public void RecordEatenItem(int itemSeq, int itemType) {
        if (!(itemSeq >= 0 && itemSeq <= MaxCitemmanSeq)|| itemType < 0) return;
        for (int i = 0, iLimit = EatenItemCount; i < iLimit; i++) {
            if (EatenItemSeqs[i] == itemSeq) {
                EatenItemTypes[i] = itemType;
                return;
            }
        }
        if (EatenItemCount < MaxEatenItemsPerSlot) {
            EatenItemSeqs[EatenItemCount] = itemSeq;
            EatenItemTypes[EatenItemCount] = itemType;
            EatenItemCount++;
        }
    }

    public bool RemoveEatenItemSeq(int itemSeq) {
        for (int i = 0, iLimit = EatenItemCount; i < iLimit; i++) {
            if (EatenItemSeqs[i] == itemSeq) {
                var last = --EatenItemCount;
                if (i < last) {
                    EatenItemSeqs[i] = EatenItemSeqs[last];
                    EatenItemTypes[i] = EatenItemTypes[last];
                }
                return true;
            }
        }
        return false;
    }

    public void ClearEatenItems() {
        EatenItemCount = 0;
    }

    public void ClearDeathDrops() {
        DeathDropCount = 0;
    }

    public void ClearSpringJump() {
        SpringJumpUntilMs = 0L;
        SpringDstRow = -1;
        SpringDstCol = -1;
        SpringDir = BotMoveDirection.None;
    }

    public void ClearShield() {
        ShieldUntilMs = 0L;
        ShieldFlashMs = SimConfig.DefaultShieldFlashMs;
        ShieldHitTriggered = false;
    }

    public void ResetEmpty() {
        HasSeat = false;
        IsSimulated = false;
        TeamId = 0;
        BomberId = 0;
        IsAlive = false;
        IsTrapped = false;
        TrappedUntilMs = 0L;
        DismountInvulnUntilMs = 0L;
        RideAnimLockUntilMs = 0L;
        ClearShield();
        ClearSpringJump();
        LastDartAtMs = long.MinValue / 4;
        PosX = 0;
        PosY = 0;
        GridRow = 0;
        GridCol = 0;
        Action = BotMoveDirection.Down.IdleAction;
        LastMoveDir = BotMoveDirection.Down;
        MoveRemainderSubPx = 0L;
        PushTargetCell = -1;
        PushDir = BotMoveDirection.None;
        PushHoldMs = 0L;
        LastBombAtMs = long.MinValue / 4;
        Stats = ActorBattleStats.FromBase();
        IntentMove = BotMoveDirection.None;
        IntentPlaceBomb = false;
        IntentUseActiveItem = false;
        IntentActiveItemDir = BotMoveDirection.None;
        ClearEatenItems();
        ClearDeathDrops();
    }

    public const int MaxEatenItemsPerSlot = 128;

    public const int MaxCitemmanSeq = 999;
}

// 紧凑水泡实体（固定槽位池复用，运行期免 GC）。
public sealed class SimBomb {
    public SimBomb() {
        Active = false;
        Id = 0;
        OwnerSlotId = 0;
        GridRow = 0;
        GridCol = 0;
        Power = 1;
        ExpireAtMs = 0L;
        LandingFuseMs = 2_000L;
        IsMoving = false;
        IsRemote = false;
        IsSpecial = false;
        State = -1;
    }

    public bool Active { get; set; }

    public int Id { get; set; }

    public int OwnerSlotId { get; set; }

    public int GridRow { get; set; }

    public int GridCol { get; set; }

    // 水泡爆炸威力（格数）。
    public int Power { get; set; }

    public long ExpireAtMs { get; set; }

    // 飞行/滑行落地后的续命引信 (ms)；常规踢/抛泡 2000ms，海豹系冲击即爆泡置 0ms（落地即同 tick 引爆）。
    public long LandingFuseMs { get; set; }

    public bool IsMoving { get; set; }

    // 是否为遥控水泡（C→S op 106 `bombFlags & 0x40`），用于危险时间图识别。
    public bool IsRemote { get; set; }

    public bool IsSpecial { get; set; }

    // `-1` = 飞行/初始， `1` = 落地静止， `0` = 引爆。
    public int State { get; set; }

    // 返回与对象池解耦的独立副本（供锁外查询或移除后返回，避免后续复用覆写）。
    public SimBomb Copy() => new SimBomb().Also(dst => {
    dst.Active = Active;
    dst.Id = Id;
    dst.OwnerSlotId = OwnerSlotId;
    dst.GridRow = GridRow;
    dst.GridCol = GridCol;
    dst.Power = Power;
    dst.ExpireAtMs = ExpireAtMs;
    dst.LandingFuseMs = LandingFuseMs;
    dst.IsMoving = IsMoving;
    dst.IsRemote = IsRemote;
    dst.IsSpecial = IsSpecial;
    dst.State = State;
        });

    public void Clear() {
        Active = false;
        State = 0;
    }
}

//
// 零堆分配的仿真事件回调接口（所有参数均为原语，避免装箱事件对象）。
//
// - 无头高速仿真传 `null`：JIT 内联后零额外开销；
// - 在线 Netty 适配层实现此接口：将事件翻译为 TCP `PKT` 与 UDP 帧；
// - 进化评测 / RL 训练可挂 [SimMetricsSink] 记录击杀、炸箱、吃道具等奖励与适应度指标。
//
public interface BattleEventSink {
    void OnActorMoved(int slotId, int posX, int posY, int action) {

    }

    void OnBombPlaced(int slotId, int bombId, int row, int col, int power) {

    }

    void OnBombStateChanged(int bombId, int ownerSlotId, int newState) {

    }

    void OnBombExploded(int bombId, int ownerSlotId, int row, int col, int power) {

    }

    void OnBoxDestroyed(int row, int col, int revealedItemSeq, int revealedItemType, int ownerSlotId) {

    }

    void OnBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol) {

    }

    void OnItemPicked(int slotId, int row, int col, int itemSeq, int itemType) {

    }

    void OnObstacleConsumed(int slotId, int row, int col) {

    }

    void OnActorTrapped(int slotId, int posX, int posY, int attackerSlotId) {

    }

    void OnActorDismounted(int slotId, int posX, int posY) {

    }

    void OnActorRescued(int slotId, int saverSlotId, int posX, int posY) {

    }

    void OnActorUsedNeedle(int slotId, int posX, int posY) {

    }

    void OnActorSpringJumped(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dirIndex) {

    }

    void OnActorShieldActivated(int slotId, long durationMs) {

    }

    void OnActorShieldBroken(int slotId, long remainingMs) {

    }

    void OnActorThrewDart(int slotId, int startX, int startY, int dirIndex, int rangePx, int targetBombId, int delayMs) {

    }

    void OnItemDropped(int slotId, int itemSeq, int itemType, int row, int col) {

    }

    void OnActorDied(int slotId, int killerSlotId) {

    }

    void OnMatchOutcomePending(SimMatchOutcome outcome, int winnerSlotId) {

    }

    void OnMatchFinished(SimMatchOutcome outcome) {

    }
}

// 单个槽位在一局无头仿真中的细粒度统计（进化适应度 & RL 奖励塑造数据源）。
public sealed class SlotMatchMetrics {
    public int SlotId { get; }

    public int TeamId { get; }

    public bool Survived { get; }

    public long SurvivalMs { get; }

    public int Kills { get; }

    public int Deaths { get; }

    public int TrapsInflicted { get; }

    public int TrapsSuffered { get; }

    public int Rescues { get; }

    public int BoxesDestroyed { get; }

    public int ItemsPicked { get; }

    public int BombsPlaced { get; }

    public int StepsMoved { get; }

    public int BoxesPushed { get; }

    public int NeedlesUsed { get; }

    public int SpringsUsed { get; }

    public int ShieldsUsed { get; }

    public int DartsThrown { get; }

    public SlotMatchMetrics(int slotId, int teamId, bool survived, long survivalMs, int kills, int deaths, int trapsInflicted, int trapsSuffered, int rescues, int boxesDestroyed, int itemsPicked, int bombsPlaced, int stepsMoved, int boxesPushed = 0, int needlesUsed = 0, int springsUsed = 0, int shieldsUsed = 0, int dartsThrown = 0) {
        SlotId = slotId;
        TeamId = teamId;
        Survived = survived;
        SurvivalMs = survivalMs;
        Kills = kills;
        Deaths = deaths;
        TrapsInflicted = trapsInflicted;
        TrapsSuffered = trapsSuffered;
        Rescues = rescues;
        BoxesDestroyed = boxesDestroyed;
        ItemsPicked = itemsPicked;
        BombsPlaced = bombsPlaced;
        StepsMoved = stepsMoved;
        BoxesPushed = boxesPushed;
        NeedlesUsed = needlesUsed;
        SpringsUsed = springsUsed;
        ShieldsUsed = shieldsUsed;
        DartsThrown = dartsThrown;
    }

    // 对应 Kotlin data class copy()：未传字段沿用当前值（可空字段传 null 亦沿用，与原版略有差异）。
    public SlotMatchMetrics Copy(int? slotId = null, int? teamId = null, bool? survived = null, long? survivalMs = null, int? kills = null, int? deaths = null, int? trapsInflicted = null, int? trapsSuffered = null, int? rescues = null, int? boxesDestroyed = null, int? itemsPicked = null, int? bombsPlaced = null, int? stepsMoved = null, int? boxesPushed = null, int? needlesUsed = null, int? springsUsed = null, int? shieldsUsed = null, int? dartsThrown = null) => new SlotMatchMetrics(slotId: slotId ?? SlotId, teamId: teamId ?? TeamId, survived: survived ?? Survived, survivalMs: survivalMs ?? SurvivalMs, kills: kills ?? Kills, deaths: deaths ?? Deaths, trapsInflicted: trapsInflicted ?? TrapsInflicted, trapsSuffered: trapsSuffered ?? TrapsSuffered, rescues: rescues ?? Rescues, boxesDestroyed: boxesDestroyed ?? BoxesDestroyed, itemsPicked: itemsPicked ?? ItemsPicked, bombsPlaced: bombsPlaced ?? BombsPlaced, stepsMoved: stepsMoved ?? StepsMoved, boxesPushed: boxesPushed ?? BoxesPushed, needlesUsed: needlesUsed ?? NeedlesUsed, springsUsed: springsUsed ?? SpringsUsed, shieldsUsed: shieldsUsed ?? ShieldsUsed, dartsThrown: dartsThrown ?? DartsThrown);

    public override bool Equals(object? obj) => obj is SlotMatchMetrics other && EqualityComparer<int>.Default.Equals(SlotId, other.SlotId) && EqualityComparer<int>.Default.Equals(TeamId, other.TeamId) && EqualityComparer<bool>.Default.Equals(Survived, other.Survived) && EqualityComparer<long>.Default.Equals(SurvivalMs, other.SurvivalMs) && EqualityComparer<int>.Default.Equals(Kills, other.Kills) && EqualityComparer<int>.Default.Equals(Deaths, other.Deaths) && EqualityComparer<int>.Default.Equals(TrapsInflicted, other.TrapsInflicted) && EqualityComparer<int>.Default.Equals(TrapsSuffered, other.TrapsSuffered) && EqualityComparer<int>.Default.Equals(Rescues, other.Rescues) && EqualityComparer<int>.Default.Equals(BoxesDestroyed, other.BoxesDestroyed) && EqualityComparer<int>.Default.Equals(ItemsPicked, other.ItemsPicked) && EqualityComparer<int>.Default.Equals(BombsPlaced, other.BombsPlaced) && EqualityComparer<int>.Default.Equals(StepsMoved, other.StepsMoved) && EqualityComparer<int>.Default.Equals(BoxesPushed, other.BoxesPushed) && EqualityComparer<int>.Default.Equals(NeedlesUsed, other.NeedlesUsed) && EqualityComparer<int>.Default.Equals(SpringsUsed, other.SpringsUsed) && EqualityComparer<int>.Default.Equals(ShieldsUsed, other.ShieldsUsed) && EqualityComparer<int>.Default.Equals(DartsThrown, other.DartsThrown);

    public override int GetHashCode() {
            var hash = new HashCode();
            hash.Add(SlotId);
            hash.Add(TeamId);
            hash.Add(Survived);
            hash.Add(SurvivalMs);
            hash.Add(Kills);
            hash.Add(Deaths);
            hash.Add(TrapsInflicted);
            hash.Add(TrapsSuffered);
            hash.Add(Rescues);
            hash.Add(BoxesDestroyed);
            hash.Add(ItemsPicked);
            hash.Add(BombsPlaced);
            hash.Add(StepsMoved);
            hash.Add(BoxesPushed);
            hash.Add(NeedlesUsed);
            hash.Add(SpringsUsed);
            hash.Add(ShieldsUsed);
            hash.Add(DartsThrown);
            return hash.ToHashCode();
        }

    public override string ToString() => $"SlotMatchMetrics(slotId={SlotId}, teamId={TeamId}, survived={Survived}, survivalMs={SurvivalMs}, kills={Kills}, deaths={Deaths}, trapsInflicted={TrapsInflicted}, trapsSuffered={TrapsSuffered}, rescues={Rescues}, boxesDestroyed={BoxesDestroyed}, itemsPicked={ItemsPicked}, bombsPlaced={BombsPlaced}, stepsMoved={StepsMoved}, boxesPushed={BoxesPushed}, needlesUsed={NeedlesUsed}, springsUsed={SpringsUsed}, shieldsUsed={ShieldsUsed}, dartsThrown={DartsThrown})";
}

public sealed class SimMetricsSink : BattleEventSink {
    public SimMetricsSink() {
        Kills = new int[DomainConstants.MaxSessionSlots];
        Deaths = new int[DomainConstants.MaxSessionSlots];
        TrapsInflicted = new int[DomainConstants.MaxSessionSlots];
        TrapsSuffered = new int[DomainConstants.MaxSessionSlots];
        Rescues = new int[DomainConstants.MaxSessionSlots];
        BoxesDestroyed = new int[DomainConstants.MaxSessionSlots];
        BoxesPushed = new int[DomainConstants.MaxSessionSlots];
        ItemsPicked = new int[DomainConstants.MaxSessionSlots];
        BombsPlaced = new int[DomainConstants.MaxSessionSlots];
        StepsMoved = new int[DomainConstants.MaxSessionSlots];
        NeedlesUsed = new int[DomainConstants.MaxSessionSlots];
        SpringsUsed = new int[DomainConstants.MaxSessionSlots];
        ShieldsUsed = new int[DomainConstants.MaxSessionSlots];
        DartsThrown = new int[DomainConstants.MaxSessionSlots];
        DeathTimeMs = Enumerable.Range(0, DomainConstants.MaxSessionSlots).Select(it => -1L).ToArray();
        _lastPosX = Enumerable.Range(0, DomainConstants.MaxSessionSlots).Select(it => int.MinValue).ToArray();
        _lastPosY = Enumerable.Range(0, DomainConstants.MaxSessionSlots).Select(it => int.MinValue).ToArray();
        CurrentElapsedMs = 0L;
    }

    public int[] Kills { get; }

    public int[] Deaths { get; }

    public int[] TrapsInflicted { get; }

    public int[] TrapsSuffered { get; }

    public int[] Rescues { get; }

    public int[] BoxesDestroyed { get; }

    public int[] BoxesPushed { get; }

    public int[] ItemsPicked { get; }

    public int[] BombsPlaced { get; }

    public int[] StepsMoved { get; }

    public int[] NeedlesUsed { get; }

    public int[] SpringsUsed { get; }

    public int[] ShieldsUsed { get; }

    public int[] DartsThrown { get; }

    public long[] DeathTimeMs { get; }

    private readonly int[] _lastPosX;

    private readonly int[] _lastPosY;

    public long CurrentElapsedMs { get; set; }

    public void Reset() {
        Array.Fill(Kills, 0);
        Array.Fill(Deaths, 0);
        Array.Fill(TrapsInflicted, 0);
        Array.Fill(TrapsSuffered, 0);
        Array.Fill(Rescues, 0);
        Array.Fill(BoxesDestroyed, 0);
        Array.Fill(BoxesPushed, 0);
        Array.Fill(ItemsPicked, 0);
        Array.Fill(BombsPlaced, 0);
        Array.Fill(StepsMoved, 0);
        Array.Fill(NeedlesUsed, 0);
        Array.Fill(SpringsUsed, 0);
        Array.Fill(ShieldsUsed, 0);
        Array.Fill(DartsThrown, 0);
        Array.Fill(DeathTimeMs, -1L);
        Array.Fill(_lastPosX, int.MinValue);
        Array.Fill(_lastPosY, int.MinValue);
        CurrentElapsedMs = 0L;
    }

    public void OnActorMoved(int slotId, int posX, int posY, int action) {
        if (!(slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) return;
        if (_lastPosX[slotId] != int.MinValue && (_lastPosX[slotId] != posX || _lastPosY[slotId] != posY)) {
            StepsMoved[slotId]++;
        }
        _lastPosX[slotId] = posX;
        _lastPosY[slotId] = posY;
    }

    public void OnBombPlaced(int slotId, int bombId, int row, int col, int power) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) BombsPlaced[slotId]++;
    }

    public void OnBoxDestroyed(int row, int col, int revealedItemSeq, int revealedItemType, int ownerSlotId) {
        if ((ownerSlotId >= 0 && ownerSlotId < DomainConstants.MaxSessionSlots)) BoxesDestroyed[ownerSlotId]++;
    }

    public void OnBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) BoxesPushed[slotId]++;
    }

    public void OnItemPicked(int slotId, int row, int col, int itemSeq, int itemType) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) ItemsPicked[slotId]++;
    }

    public void OnActorTrapped(int slotId, int posX, int posY, int attackerSlotId) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) TrapsSuffered[slotId]++;
        if ((attackerSlotId >= 0 && attackerSlotId < DomainConstants.MaxSessionSlots)&& attackerSlotId != slotId) {
            TrapsInflicted[attackerSlotId]++;
        }
    }

    public void OnActorRescued(int slotId, int saverSlotId, int posX, int posY) {
        if ((saverSlotId >= 0 && saverSlotId < DomainConstants.MaxSessionSlots)) Rescues[saverSlotId]++;
    }

    public void OnActorUsedNeedle(int slotId, int posX, int posY) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) NeedlesUsed[slotId]++;
    }

    public void OnActorSpringJumped(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dirIndex) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) SpringsUsed[slotId]++;
    }

    public void OnActorShieldActivated(int slotId, long durationMs) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) ShieldsUsed[slotId]++;
    }

    public void OnActorThrewDart(int slotId, int startX, int startY, int dirIndex, int rangePx, int targetBombId, int delayMs) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) DartsThrown[slotId]++;
    }

    public void OnActorDied(int slotId, int killerSlotId) {
        if ((slotId >= 0 && slotId < DomainConstants.MaxSessionSlots)) {
            Deaths[slotId]++;
            if (DeathTimeMs[slotId] < 0L) DeathTimeMs[slotId] = CurrentElapsedMs;
        }
        if ((killerSlotId >= 0 && killerSlotId < DomainConstants.MaxSessionSlots)&& killerSlotId != slotId) {
            Kills[killerSlotId]++;
        }
    }

    public SlotMatchMetrics SnapshotSlot(SimSlotState slot, long totalElapsedMs) {
        var s = slot.SlotId;
        var survived = slot.IsAlive;
        var survival = (survived || DeathTimeMs[s] < 0L ? totalElapsedMs : DeathTimeMs[s]);
        return new SlotMatchMetrics(slotId: s, teamId: slot.TeamId, survived: survived, survivalMs: survival, kills: Kills[s], deaths: Deaths[s], trapsInflicted: TrapsInflicted[s], trapsSuffered: TrapsSuffered[s], rescues: Rescues[s], boxesDestroyed: BoxesDestroyed[s], itemsPicked: ItemsPicked[s], bombsPlaced: BombsPlaced[s], stepsMoved: StepsMoved[s], boxesPushed: BoxesPushed[s], needlesUsed: NeedlesUsed[s], springsUsed: SpringsUsed[s], shieldsUsed: ShieldsUsed[s], dartsThrown: DartsThrown[s]);
    }
}


// Kotlin 作用域函数与集合访问的等价辅助（仅供 Game.Sim/Bot/Headless 内部使用）。
internal static class SimScopeHelpers {
    public static T Also<T>(this T self, Action<T> block) {
        block(self);
        return self;
    }

    public static R Let<T, R>(this T self, Func<T, R> block) => block(self);

    public static T Apply<T>(this T self, Action<T> block) {
        block(self);
        return self;
    }

    public static T? TakeIf<T>(this T self, Func<T, bool> predicate) where T : class =>
        predicate(self) ? self : null;

    public static T? TakeUnless<T>(this T self, Func<T, bool> predicate) where T : class =>
        predicate(self) ? null : self;

    public static R Run<T, R>(this T self, Func<T, R> block) => block(self);

    public static void Let<T>(this T self, Action<T> block) => block(self);

    public static void Run<T>(this T self, Action<T> block) => block(self);

    // 对应 Kotlin ?.let：接收者为 null 时不执行。
    public static R? LetOrNull<T, R>(T? self, Func<T, R> block) where T : class =>
        self is null ? default : block(self);

    public static void LetOrNull<T>(T? self, Action<T> block) where T : class {
        if (self is not null) {
            block(self);
        }
    }

    public static T? AlsoOrNull<T>(T? self, Action<T> block) where T : class {
        if (self is not null) {
            block(self);
        }
        return self;
    }

    public static T? ApplyOrNull<T>(T? self, Action<T> block) where T : class {
        if (self is not null) {
            block(self);
        }
        return self;
    }

    public static R? RunOrNull<T, R>(T? self, Func<T, R> block) where T : class =>
        self is null ? default : block(self);

    public static T? TakeIfOrNull<T>(T? self, Func<T, bool> predicate) where T : class =>
        self is not null && predicate(self) ? self : null;

    public static T? TakeUnlessOrNull<T>(T? self, Func<T, bool> predicate) where T : class =>
        self is not null && !predicate(self) ? self : null;

    // 对应 Kotlin List.getOrNull：越界返回 null。
    public static T? GetOrNull<T>(this IReadOnlyList<T> self, int index) =>
        index >= 0 && index < self.Count ? self[index] : default;

    // 对应 Kotlin Map.get（缺失返回 null）的值类型版本。
    public static TValue? GetValueOrNull<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> self, TKey key)
        where TKey : notnull
        where TValue : struct =>
        self.TryGetValue(key, out var value) ? value : null;
}

