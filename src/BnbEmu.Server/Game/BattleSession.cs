// 移植自 BnbEmu main/kotlin/bnbemu/server/BattleSession.kt（基线 e5f5491），逐函数对照。
// 差异仅在装配：EventLoop → GameContext.Executor（单线程串行语义不变），
// 全局 BattleUdpBridge/debugMode → GameContext.BattleUdp / Config.DebugMode，
// BattleConfig 为不可变 record，怪物换盘改时限时以 with 替换快照。
using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Game.Sim;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

// ============================================================================
// 局内包第 1 栏 E2「context 槽号」= 客户端 CGameContext 在 CGameStage 里的下标（0/1/2），不是房间号。
// 客户端拿它做整包校验（sub_54A3EA op139 开头 E2 != sub_532BC3(ctx) 就直接丢弃），
// 服务端只能在开局按玩法算出：普通对局 0、特殊 stage 1、怪物玩法 2（sub_55596B）。
// 有请求包可回显的（op106 → op139、op110 → op143）仍原样回显客户端给的值。
// ============================================================================

/// <summary>局内 context 槽号常量（见文件头说明）。</summary>
public static class BattleContext
{
    public const int Normal = 0;
    public const int SpecialStage = 1;
    public const int Monster = 2;

    /// <summary>
    /// 飞机事件在客户端事件链里的事件 id，恒 1（CGameContext 构造时塞入的唯一 CGOItemBird，
    /// 其 +0x104 事件 id 写死 1）。第一条条目的 dropRow 同时决定起飞高度，故空投条目按 dropRow 升序。
    /// </summary>
    public const int AirplaneEventId = 1;
}

/// <summary>
/// 槽位在本局内的生命状态。
/// 与 Slot.State（meta[0] 的房间旗标 Closed/Chief/Ready）无关，那个是房间座位状态。
/// </summary>
public enum SlotMatchState
{
    /// <summary>本局不参战（空槽）：不参与胜负统计，也不接受阵亡上报。</summary>
    OutOfMatch,

    /// <summary>参战且存活。</summary>
    Alive,

    /// <summary>参战且已阵亡（阵亡已上报；同一槽位后续的重复上报忽略）。</summary>
    Dead,
}

/// <summary>单局战斗内单个槽位的控制者身份快照（由 SlotOccupant 开局定格，编译期杜绝非法组合）。</summary>
public abstract record BattleActor
{
    private BattleActor()
    {
    }

    public sealed record None : BattleActor;

    public sealed record Human(int UserId) : BattleActor;

    public sealed record ServerBot(int UserId, string BrainId) : BattleActor;

    public sealed record ClientAi(int AiLevel) : BattleActor;
}

/// <summary>
/// 单局战斗内单个槽位的不可变开局规格（由 Room.StartGame 或测试构造并传入 BattleSession）。
/// 开局一次性写入底层 BattleSimulation.Slots，运行期统一经 BattleSlotState 委托视图访问。
/// </summary>
public sealed record BattleSlotInit(
    int SlotId,
    BattleActor? Actor = null,
    int TeamId = GameResultPacket.WinnerTeamHuman,
    int BomberId = 0,
    int SpawnPosX = -1,
    int SpawnPosY = -1)
{
    public BattleActor Actor { get; init; } = Actor ?? new BattleActor.None();

    public bool HasSeat => Actor is not BattleActor.None;
}

/// <summary>
/// 单局战斗内单个槽位的轻量委托视图（直接代理底层 SimSlotState，零同步拷贝）。
/// 物理位置、网格坐标、受困与存活状态唯一存储于 BattleSimulation.Slots，
/// 本类仅附加开局定格的在线控制者身份 Actor。
/// </summary>
public sealed class BattleSlotState : IBotSlotState
{
    private readonly SimSlotState _simSlot;

    internal BattleSlotState(int slotId, BattleActor actor, SimSlotState simSlot)
    {
        SlotId = slotId;
        Actor = actor;
        _simSlot = simSlot;
    }

    public int SlotId { get; }

    public BattleActor Actor { get; }

    public int TeamId => _simSlot.TeamId;

    /// <summary>网格行号（历史命名 GridX = row，直接代理 SimSlotState.GridRow）。</summary>
    public int GridX
    {
        get => _simSlot.GridRow;
        set => _simSlot.GridRow = value;
    }

    /// <summary>网格列号（历史命名 GridY = col，直接代理 SimSlotState.GridCol）。</summary>
    public int GridY
    {
        get => _simSlot.GridCol;
        set => _simSlot.GridCol = value;
    }

    public int PosX
    {
        get => _simSlot.PosX;
        set => _simSlot.PosX = value;
    }

    public int PosY
    {
        get => _simSlot.PosY;
        set => _simSlot.PosY = value;
    }

    public int Dir
    {
        get => _simSlot.Action;
        set => _simSlot.Action = value;
    }

    public bool IsTrapped
    {
        get => _simSlot.IsTrapped;
        set => _simSlot.IsTrapped = value;
    }

    public long TrappedUntilMs
    {
        get => _simSlot.TrappedUntilMs;
        set => _simSlot.TrappedUntilMs = value;
    }

    public SlotMatchState MatchState
    {
        get => !_simSlot.HasSeat
            ? SlotMatchState.OutOfMatch
            : _simSlot.IsAlive
                ? SlotMatchState.Alive
                : SlotMatchState.Dead;
        internal set
        {
            switch (value)
            {
                case SlotMatchState.OutOfMatch:
                    _simSlot.HasSeat = false;
                    _simSlot.IsAlive = false;
                    _simSlot.IsTrapped = false;
                    _simSlot.TrappedUntilMs = 0L;
                    break;
                case SlotMatchState.Alive:
                    _simSlot.HasSeat = true;
                    _simSlot.IsAlive = true;
                    break;
                case SlotMatchState.Dead:
                    _simSlot.IsAlive = false;
                    _simSlot.IsTrapped = false;
                    _simSlot.TrappedUntilMs = 0L;
                    break;
            }
        }
    }

    public bool HasSeat => _simSlot.HasSeat;

    public bool IsAlive => _simSlot.HasSeat && _simSlot.IsAlive;

    public bool IsInMatch => _simSlot.HasSeat;

    // ---- IBotSlotState（BotDriver 解耦接口）----
    BotSlotMatchState IBotSlotState.MatchState => MatchState switch
    {
        SlotMatchState.Alive => BotSlotMatchState.Alive,
        SlotMatchState.Dead => BotSlotMatchState.Dead,
        _ => BotSlotMatchState.OutOfMatch,
    };

    string? IBotSlotState.BotBrainId => (Actor as BattleActor.ServerBot)?.BrainId;

    int IBotSlotState.BotUserId => (Actor as BattleActor.ServerBot)?.UserId ?? 0;

    public override string ToString() =>
        $"BattleSlotState(slotId={SlotId}, actor={Actor}, teamId={TeamId}, " +
        $"grid=({GridX},{GridY}), pos=({PosX},{PosY}), dir={Dir}, " +
        $"isTrapped={IsTrapped}, matchState={MatchState})";
}

/// <summary>飞机空投单个落点（原 handler/battle/AirplaneDropReq.kt 的 AirplaneDropTarget，Game 侧入参形状）。</summary>
public sealed record AirplaneDropTarget(int ItemType, int Row, int Col);

/// <summary>
/// 单局战斗会话（对局生命周期管理：进入战斗创建、回到房间销毁）。
/// 维护局内所有战斗状态与定时任务（全部归 GameExecutor 串行）：
/// - OnTick 主循环（水泡倒计时、服务端 Bot 步进、对局超时检测）
/// - 水泡注册 / 移动（op 107 → op 141）/ 飞镖命中引爆（op 108 → op 138）/ 发射泡延时激活
/// - 推箱子去重（op 109 → op 142）、电钻（op 124 → op 156）、飞机空投（op 132 → op 172）
/// - 参战槽位生命状态、死亡上报（op 154 action=5）、只剩一队（op 112 action=0x60）
///   与按阵营胜负结算（op 169/150 → op 155）
/// 同时实现 IBotBattleHost（Bot 驱动宿主）供 BotBattleRunner 调用。
/// </summary>
public sealed class BattleSession : IBotBattleHost
{
    /// <summary>对局结算写回档案后的按槽进度与收益快照，用于组装 S→C op 150 GameResult。</summary>
    public sealed record MatchSettlement(IReadOnlyDictionary<int, SlotReward>? SlotRewards = null)
    {
        public IReadOnlyDictionary<int, SlotReward> SlotRewards { get; init; } =
            SlotRewards ?? new Dictionary<int, SlotReward>();
    }

    public sealed record SlotReward(int ExpBefore, int ExpAfter, int LucciGained);

    public enum Phase
    {
        Created,
        Running,
        ResultDispatched,
        Destroyed,
    }

    public abstract record MatchOutcome
    {
        private MatchOutcome()
        {
        }

        public abstract int WinnerTeamValue { get; }

        public sealed record TeamWin(int TeamId) : MatchOutcome
        {
            public override int WinnerTeamValue => TeamId;
        }

        public sealed record Draw : MatchOutcome
        {
            public override int WinnerTeamValue => GameResultPacket.WinnerTeamDraw;
        }
    }

    private enum MatchEndTrigger
    {
        DeathReport,
        LastTeamStanding,
        Timeout,
        MonsterClear,
    }

    // 可移动箱子 (CGOTileMovableBox) 的最新推动状态。来源 C→S op 109，消费后必须广播 S→C op 142：
    // 客户端只做格子校验 + 入队，没有任何本地位移预测，不回包箱子在任何客户端都不动。
    public sealed record MovableBoxState(int GridX, int GridY, int TargetX, int TargetY, int SlotId);

    // C→S op 107 水泡移动（抛掷/踢出）去重状态：服务端必须把前 7 字节以 op 141 原样广播（含踢泡者本人），
    // 不要回 op 107（EN 局内分发器没有 0x6B 分支）。窗口见 BattleConfig.BombMoveDedupeWindowMs。
    public sealed record BombMoveState(int Kind, int BombId, int FromX, int FromY, int ToX, int ToY);

    public sealed record DartDetonation(int BombId, int TargetObjectId, int GridX, int GridY, int DelayMs);

    public const int MonsterBombIdFirst = 0x6000;
    public const int MonsterBombIdLast = 0x7FFF;

    /// <summary>客户端 CItemMan 动态道具序号保留区间（含端点）：0..599 开局地图/箱子道具，600..999 局内动态掉落。</summary>
    public const int DynamicItemSeqFirst = 600;
    public const int DynamicItemSeqLast = 999;

    /// <summary>命中钉子的真人发射泡等待客户端 op 108 的服务端兜底宽限（ms），覆盖 RTT + 客户端 tick 对齐抖动。</summary>
    public const long LaunchedBombPinFallbackMarginMs = 200L;

    private readonly GameContext _game;
    private readonly Action<OutboundPacket[]> _broadcastAll;
    private readonly Func<IEnumerable<ClientSession>> _clientsProvider;
    private readonly Func<ClientSession?> _hostClientProvider;
    private readonly Func<IReadOnlyList<GameResultSlotSnapshot>> _resultSlotsProvider;
    private readonly Func<MatchOutcome, MatchSettlement?> _onMatchFinished;
    private readonly Func<BattleSession, bool> _onReturnToRoom;
    private readonly Func<long> _clock;

    /// <param name="game">所属游戏上下文（执行器/配置/UDP 桥/日志）。</param>
    /// <param name="config">本局战斗配置快照（缺省取 game.Config.Battle）。</param>
    /// <param name="contextSlot">局内包 context 槽号（见 BattleContext），开局定格、运行期不变。</param>
    /// <param name="gameClockBaseMs">本局 op 136 下发给客户端的 CGameClock 基准；op 172 的 timeMs 必须用它换算，
    /// 正常开局由 StartGame 处理器传入与 op 136 完全相同的值，缺省用单调时钟兜底。</param>
    /// <param name="resultSlotsProvider">结算名册快照提供者（Room.ResultSlotSnapshots）。</param>
    /// <param name="clock">单调毫秒时钟（测试可注入虚拟时钟；缺省墙钟毫秒，与原 nowMs 语义一致）。</param>
    public BattleSession(
        GameContext game,
        BattleConfig? config = null,
        int contextSlot = BattleContext.Normal,
        int mapId = 0,
        int randomSeed = 0,
        int channelGrade = 0,
        int? gameClockBaseMs = null,
        bool isPracticeMode = false,
        BattleSlotInit[]? initialSlots = null,
        Action<OutboundPacket[]>? broadcastAll = null,
        Func<IEnumerable<ClientSession>>? clientsProvider = null,
        Func<ClientSession?>? hostClientProvider = null,
        Func<IReadOnlyList<GameResultSlotSnapshot>>? resultSlotsProvider = null,
        Func<MatchOutcome, MatchSettlement?>? onMatchFinished = null,
        Func<BattleSession, bool>? onReturnToRoom = null,
        Func<long>? clock = null)
    {
        _game = game;
        Config = config ?? game.Config.Battle;
        ContextSlot = contextSlot;
        MapId = mapId;
        RandomSeed = randomSeed;
        ChannelGrade = channelGrade;
        GameClockBaseMs = gameClockBaseMs ?? ServerClockMs();
        IsPracticeMode = isPracticeMode;
        var slots = initialSlots ?? Enumerable.Range(0, DomainConstants.MaxSessionSlots)
            .Select(i => new BattleSlotInit(i)).ToArray();
        _broadcastAll = broadcastAll ?? (_ => { });
        _clientsProvider = clientsProvider ?? (() => Enumerable.Empty<ClientSession>());
        _hostClientProvider = hostClientProvider ?? (() => _clientsProvider().FirstOrDefault());
        _resultSlotsProvider = resultSlotsProvider ?? (() => Array.Empty<GameResultSlotSnapshot>());
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _onReturnToRoom = onReturnToRoom ?? (_ => false);
        _onMatchFinished = onMatchFinished ?? (outcome =>
        {
            var draw = outcome is MatchOutcome.Draw;
            var rewards = new Dictionary<int, SlotReward>();
            for (var idx = 0; idx < slots.Length; idx++)
            {
                if (slots[idx].Actor is not BattleActor.Human)
                {
                    continue;
                }

                var won = outcome is MatchOutcome.TeamWin win && win.TeamId == slots[idx].TeamId;
                var exp = draw ? Config.DrawExpAfter : won ? Config.WinExpAfter : Config.LoseExpAfter;
                var lucci = draw ? Config.DrawLucci : won ? Config.WinLucci : Config.LoseLucci;
                rewards[idx] = new SlotReward(0, exp, lucci);
            }

            return new MatchSettlement(rewards);
        });

        // 底层纯确定性仿真内核（与无头模拟共用唯一物理、地形、火焰与道具成长实现）。
        Sim = BattleSimulation.FromMapTemplate(
            template: MapCatalog.Of(mapId),
            mapId: mapId,
            slotSpecs: slots.Where(s => s.HasSeat).Select(s =>
            {
                var isBot = s.Actor is BattleActor.ServerBot;
                var hasExplicitSpawn = s.SpawnPosX >= 0 && s.SpawnPosY >= 0;
                return new SimSlotSpec(
                    slotId: s.SlotId,
                    teamId: s.TeamId,
                    bomberId: s.BomberId,
                    isSimulated: isBot,
                    // 显式给了真实出生点时直接灌入；未给时 Bot 由地图模板出生点/默认格填充，
                    // 真人/客户端 AI 保持 (0,0) 表示尚未上报位置
                    spawnPosX: hasExplicitSpawn ? s.SpawnPosX : isBot ? -1 : 0,
                    spawnPosY: hasExplicitSpawn ? s.SpawnPosY : isBot ? -1 : 0);
            }).ToArray(),
            randomSeed: randomSeed,
            config: ToSimConfig(Config.Sim).Copy(
                enableDeathItemDrop: contextSlot != BattleContext.Monster && Config.Sim.EnableDeathItemDrop),
            channelGrade: channelGrade,
            isPracticeMode: isPracticeMode);

        SlotStates = new BattleSlotState[DomainConstants.MaxSessionSlots];
        for (var idx = 0; idx < SlotStates.Length; idx++)
        {
            var actor = idx < slots.Length ? slots[idx].Actor : new BattleActor.None();
            SlotStates[idx] = new BattleSlotState(idx, actor, Sim.Slots[idx]);
        }

        _auditDestroyedBoxCells = new bool[Sim.Width * Sim.Height];
    }

    /// <summary>本局战斗配置快照（怪物换盘改时限时整体替换，见 ResumeAfterStageTransition）。</summary>
    public BattleConfig Config { get; private set; }

    public int ContextSlot { get; }

    public int MapId { get; }

    public int RandomSeed { get; }

    public int ChannelGrade { get; }

    public int GameClockBaseMs { get; }

    public bool IsPracticeMode { get; }

    /// <summary>底层纯确定性仿真内核。</summary>
    public BattleSimulation Sim { get; }

    public int BoardWidth => Sim.Width;

    public int BoardHeight => Sim.Height;

    public Phase CurrentPhase { get; private set; } = Phase.Created;

    public bool IsDestroyed => CurrentPhase == Phase.Destroyed;

    /// <summary>各槽位的轻量委托视图数组，运行时字段直接代理 Sim.Slots，无双份存储。</summary>
    public BattleSlotState[] SlotStates { get; }

    public int ActiveSlotCount => SlotStates.Count(s => s.HasSeat);

    /// <summary>怪物模式控制器；仅怪物模式对局实例化，随本会话销毁自动释放。</summary>
    public MonsterBattleController? Monster { get; internal set; }

    /// <summary>服务端 PvP Bot 局内驱动器；仅存在 ServerBot 时挂载，随本会话销毁自动释放。</summary>
    public BotBattleRunner? BotRunner { get; internal set; }

    /// <summary>活跃水泡数量（只读，底层权威存储位于 Sim）。</summary>
    public int ActiveBombCount => Sim.ActiveBombCount;

    /// <summary>是否已经触发结算调度（防止重复调度）。</summary>
    public bool GameOverSent { get; private set; }

    private bool DebugMode => _game.Config.DebugMode;

    private ILogger? Logger => _game.Logger;

    // 已发过的真人交叉探测 (fromSlot, toSlot, target) 组合；每局只发一次，端点变化时重新发。
    private readonly ConcurrentDictionary<(int, int, IPEndPoint), byte> _humanCrossProbesSent = new();

    private int _nextMonsterBombId = MonsterBombIdFirst;
    private int _nextScriptBombId = MapScriptBombPacket.MapScriptBombIdFirst;
    private int _nextDynamicItemSeq = DynamicItemSeqFirst;

    private readonly Dictionary<int, MovableBoxState> _movableBoxes = new();
    private readonly Dictionary<int, long> _movableBoxSentAt = new();
    private readonly Dictionary<int, BombMoveState> _bombMoves = new();
    private readonly Dictionary<int, long> _bombMoveSentAt = new();
    private readonly Dictionary<int, DartDetonation> _dartDetonations = new();
    private readonly HashSet<IDisposable> _dartDetonationFutures = new();
    private readonly Dictionary<int, IDisposable> _launchedBombActivations = new();
    private readonly HashSet<IDisposable> _managedFutures = new();
    private readonly bool[] _auditDestroyedBoxCells;

    private sealed record BombExplosionAudit(int BombId, int OwnerSlot, int Row, int Col, int Power);

    private long _matchStartTimeMs;
    private long _lastTickAtMs;

    // 是否已经实际发出 op 169/150（在 gameOverDelayMs 缓冲期内为 false，供同灭升级平局判断）
    private bool _resultDispatched;
    private MatchOutcome? _pendingOutcome;
    private MatchEndTrigger? _pendingTrigger;
    private bool _backSent;

    private IDisposable? _tickFuture;
    private IDisposable? _gameOverFuture;
    private IDisposable? _backToRoomFuture;

    /// <summary>服务端单调时钟毫秒（原 packet/battle/GameStart.kt 的 serverClockMs，op 136 clockBaseMs 来源）。</summary>
    public static int ServerClockMs() => (int)(Environment.TickCount64);

    /// <summary>Configuration.SimConfig → Game.Sim.SimConfig 逐字段映射（两处同名类型，见 PROGRESS 集成点）。</summary>
    internal static Sim.SimConfig ToSimConfig(Configuration.SimConfig sim) => new(
        bombFuseMs: sim.BombFuseMs,
        flameWindowMs: sim.FlameWindowMs,
        trappedTimeoutMs: sim.TrappedTimeoutMs,
        mountLockMs: sim.MountLockMs,
        dismountInvulnMs: sim.DismountInvulnMs,
        dismountLockMs: sim.DismountLockMs,
        minBombCooldownMs: sim.MinBombCooldownMs,
        dartCooldownMs: sim.DartCooldownMs,
        boxPushHoldMs: sim.BoxPushHoldMs,
        boxSlideMs: sim.BoxSlideMs,
        defaultLandingFuseMs: sim.DefaultLandingFuseMs,
        launchedBombActivationDelayMs: sim.LaunchedBombActivationDelayMs,
        matchTimeoutMs: sim.MatchTimeoutMs,
        gameOverDelayMs: sim.GameOverDelayMs,
        enableChainDetonation: sim.EnableChainDetonation,
        enableAutoOutcome: sim.EnableAutoOutcome,
        enableDeathItemDrop: sim.EnableDeathItemDrop,
        deathDropPercent: sim.DeathDropPercent);

    /// <summary>断言当前调用位于游戏逻辑线程（原 assertInEventLoop），防止跨线程无锁读写。</summary>
    /// <summary>供怪物控制器读取的调试开关（与原版全局 Config.debugMode 等价的会话快照）。</summary>
    internal bool GameConfigDebugMode => _game.Config.DebugMode;

    /// <summary>供怪物控制器使用的日志器（与对局共用装配）。</summary>
    internal ILogger? GameLogger => _game.Logger;

    internal void AssertInEventLoop()
    {
        if (!_game.Executor.IsOnGameThread)
        {
            throw new InvalidOperationException(
                $"BattleSession 操作必须在游戏逻辑线程内执行，当前线程={Environment.CurrentManagedThreadId}");
        }
    }

    /// <summary>统一单调时钟（毫秒）；测试注入虚拟时钟时跟随注入值推进。</summary>
    internal long NowMs() => _clock();

    internal long ElapsedAuditMs(long? now = null)
    {
        var at = now ?? NowMs();
        return _matchStartTimeMs > 0L ? Math.Max(at - _matchStartTimeMs, 0L) : 0L;
    }

    private void MarkDestroyedBoxCell(int row, int col)
    {
        if (row >= 0 && row < BoardHeight && col >= 0 && col < BoardWidth)
        {
            _auditDestroyedBoxCells[row * BoardWidth + col] = true;
        }
    }

    internal bool WasBoxDestroyedAt(int row, int col) =>
        row >= 0 && row < BoardHeight && col >= 0 && col < BoardWidth &&
        _auditDestroyedBoxCells[row * BoardWidth + col];

    /// <summary>返回当前全部活跃水泡的解耦副本列表（供测试/诊断安全读取）。</summary>
    public IReadOnlyList<SimBomb> ActiveBombs() => Sim.CopyActiveBombs();

    /// <summary>
    /// 若该 (fromSlot, toSlot, target) 组合尚未发过真人交叉探测，记下并返回 true；发过返回 false。
    /// 线程安全（BattleUdpBridge 从 UDP 接收线程与游戏线程两处调用）。
    /// </summary>
    public bool ClaimHumanCrossProbe(int fromSlot, int toSlot, IPEndPoint target) =>
        _humanCrossProbesSent.TryAdd((fromSlot, toSlot, target), 0);

    public BattleSlotState? SlotState(int slotId) =>
        slotId >= 0 && slotId < SlotStates.Length ? SlotStates[slotId] : null;

    public void UpdateSlotGrid(int slotId, int gridX, int gridY)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        Sim.SyncExternalGrid(slotId, row: gridX, col: gridY);
    }

    public void Broadcast(params OutboundPacket[] packets)
    {
        if (IsDestroyed || packets.Length == 0)
        {
            return;
        }

        _broadcastAll(packets);
    }

    /// <summary>启动对局主循环（tick 定时任务与开局计时）。</summary>
    public void Start()
    {
        AssertInEventLoop();
        if (CurrentPhase == Phase.Destroyed)
        {
            return;
        }

        _tickFuture?.Dispose();
        _gameOverFuture?.Dispose();
        _backToRoomFuture?.Dispose();
        _gameOverFuture = null;
        _backToRoomFuture = null;

        // 每局开局清空上一局的真人 UDP 端点映射，避免 Bot 探测继续发向死端点；
        // 新一局端点由开局后的握手与局内帧重新学习。
        _game.BattleUdp?.ResetSessionEndpoints();

        // 每局开局把槽位生命状态重置成（座位上有人 ? Alive : OutOfMatch）并清结算标志。
        // 这里同时把「谁参战」定格成一局开始时的快照：对局中途有人离开也不会把他从结算名单里抹掉。
        GameOverSent = false;
        _resultDispatched = false;
        _pendingOutcome = null;
        _pendingTrigger = null;
        _backSent = false;
        foreach (var state in SlotStates)
        {
            state.MatchState = state.HasSeat ? SlotMatchState.Alive : SlotMatchState.OutOfMatch;
            state.IsTrapped = false;
            state.TrappedUntilMs = 0L;
        }

        CurrentPhase = Phase.Running;
        Array.Fill(_auditDestroyedBoxCells, false);
        var now = NowMs();
        _matchStartTimeMs = now;
        _lastTickAtMs = now;
        Sim.SyncClock(now, resetElapsed: true);
        BotRunner?.Init(now);
        if (DebugMode)
        {
            var mapName = MapCatalog.Of(MapId)?.Name ?? "unknown";
            var seated = string.Join(", ", SlotStates.Where(s => s.HasSeat).Select(s =>
                $"slot={s.SlotId}({s.Actor},team={s.TeamId},bomber={Sim.Slots[s.SlotId].BomberId},pos=({s.PosX},{s.PosY}),cell=({s.GridX},{s.GridY}))"));
            Logger?.LogDebug(
                "[BattleAudit][start] +0ms mapId={MapId}({MapName}) board={W}x{H} ctx={Ctx} seed={Seed} slots=[{Seated}]",
                MapId, mapName, BoardWidth, BoardHeight, ContextSlot, RandomSeed, seated);
        }

        _tickFuture = _game.Executor.SchedulePeriodic(
            TimeSpan.FromMilliseconds(BattleConfig.TickIntervalMs), OnTick);
        // 原版 scheduleAtFixedRate initialDelay=0：首 tick 立即投递，不等第一个周期。
        _game.Executor.Post(OnTick);

        // 开局交叉探测：端点若已在开局前学到立即发一次；否则等握手学到端点后由 ProbeAllBattles 补发。
        if (_game.BattleUdp is { } udp && _game.AllRooms().FirstOrDefault(r => ReferenceEquals(r.Battle, this)) is { } room)
        {
            udp.SendHumanCrossProbes(room);
        }
    }

    // CGameSession::Update - 定时更新水泡倒计时并广播爆炸状态；超过对局时限自动判平局结束。
    // 注意 S→C op 138 SetBombState 已完整处理引爆/水柱/炸箱/爆道具，绝不可追加 op 148（那是放地面障碍物）。
    private void OnTick()
    {
        if (CurrentPhase != Phase.Running)
        {
            return;
        }

        var now = NowMs();
        var dtMs = Math.Clamp(now - _lastTickAtMs, 1L, 200L);
        _lastTickAtMs = now;
        if (DebugMode && dtMs >= 100L)
        {
            Logger?.LogWarning(
                "[BattleAudit][tick] +{Elapsed}ms 帧间隔抖动 dt={Dt}ms activeBombs={Bombs}",
                ElapsedAuditMs(now), dtMs, Sim.ActiveBombCount);
        }

        var timedOut = !GameOverSent && Config.Sim.MatchTimeoutMs > 0L && _matchStartTimeMs > 0L &&
            now - _matchStartTimeMs >= Config.Sim.MatchTimeoutMs;
        if (timedOut)
        {
            OnMatchTimeout();
            return;
        }

        if (Sim.ActiveBombCount > 0 || Sim.HasPendingDartDetonations)
        {
            RunBombPhase(now, "水泡引爆", sink => Sim.AdvanceBombsAt(now, sink));
        }
        else
        {
            Sim.SyncClock(now);
        }

        if (!IsDestroyed && !GameOverSent)
        {
            BotRunner?.Tick(now, dtMs);
        }
    }

    private sealed class BombPhaseSink(BattleSession outer, List<int> state1Ids, List<int> monsterExplosions,
        List<int> otherExplosions, List<BombExplosionAudit>? explodedAudits, List<string>? waveDestroyedBoxes)
        : BattleEventSink
    {
        public void OnBombStateChanged(int bombId, int ownerSlotId, int newState)
        {
            if (newState == 1)
            {
                if (!state1Ids.Contains(bombId))
                {
                    state1Ids.Add(bombId);
                }
            }
            else if (newState == 0)
            {
                // 发射型水泡在落地激活排程到期前若被连锁引爆，客户端仍为未激活；
                // 取消延时排程的同时必须补发 state=1（且先于 state=0），防止 state=0 被静默忽略。
                if (outer._launchedBombActivations.Remove(bombId, out var pending))
                {
                    pending.Dispose();
                    if (!state1Ids.Contains(bombId))
                    {
                        state1Ids.Add(bombId);
                    }
                }

                if (ownerSlotId == BombFlag.MonsterBombSlot)
                {
                    monsterExplosions.Add(bombId);
                }
                else
                {
                    otherExplosions.Add(bombId);
                }
            }
        }

        public void OnBombExploded(int bombId, int ownerSlotId, int row, int col, int power) =>
            explodedAudits?.Add(new BombExplosionAudit(bombId, ownerSlotId, row, col, power));

        public void OnBoxDestroyed(int row, int col, int revealedItemSeq, int revealedItemType, int ownerSlotId)
        {
            outer.MarkDestroyedBoxCell(row, col);
            waveDestroyedBoxes?.Add($"({row},{col})->seq={revealedItemSeq},type={revealedItemType},owner={ownerSlotId}");
        }
    }

    private void RunBombPhase(long now, string auditLabel, Action<BattleEventSink> block, BombExplosionAudit? seedAudit = null)
    {
        var state1Ids = new List<int>(4);
        var monsterExplosions = new List<int>(4);
        var otherExplosions = new List<int>(4);
        List<BombExplosionAudit>? explodedAudits = null;
        List<string>? waveDestroyedBoxes = null;
        if (DebugMode)
        {
            explodedAudits = new List<BombExplosionAudit>(4);
            if (seedAudit is not null)
            {
                explodedAudits.Add(seedAudit);
            }

            waveDestroyedBoxes = new List<string>(4);
        }

        block(new BombPhaseSink(this, state1Ids, monsterExplosions, otherExplosions, explodedAudits, waveDestroyedBoxes));

        if (IsDestroyed)
        {
            return;
        }

        // 先下发 state=1（含怪物海豹系 landingFuseMs==0 冲击即爆泡的落地激活），再发 state=0 引爆
        foreach (var id in state1Ids)
        {
            Broadcast(new SetBombStatePacket(id, State: 1));
            if (DebugMode)
            {
                Logger?.LogDebug("[BattleAudit][op138] +{Elapsed}ms 落地激活(tick): bombId={Id} state=1", ElapsedAuditMs(now), id);
            }
        }

        if (monsterExplosions.Count > 0)
        {
            Broadcast(new SetBombStateBatchPacket(monsterExplosions));
            if (DebugMode)
            {
                Logger?.LogDebug(
                    "[BattleAudit][op138] +{Elapsed}ms 怪物泡批引爆: bombIds=[{Ids}] state=0",
                    ElapsedAuditMs(now), string.Join(",", monsterExplosions));
            }
        }

        foreach (var id in otherExplosions)
        {
            Broadcast(new SetBombStatePacket(id, State: 0));
        }

        if (explodedAudits is { Count: > 0 })
        {
            var elapsed = ElapsedAuditMs(now);
            if (explodedAudits.Count == 1)
            {
                var audit = explodedAudits[0];
                Logger?.LogDebug(
                    "[BattleAudit][op138] +{Elapsed}ms {Label}: bombId={Id} owner={Owner} grid=({Row},{Col}) power={Power} destroyed=[{Boxes}] remainingBombs={Remain}",
                    elapsed, auditLabel, audit.BombId, audit.OwnerSlot, audit.Row, audit.Col, audit.Power,
                    string.Join(",", waveDestroyedBoxes ?? []), Sim.ActiveBombCount);
            }
            else
            {
                foreach (var audit in explodedAudits)
                {
                    Logger?.LogDebug(
                        "[BattleAudit][op138] +{Elapsed}ms {Label}: bombId={Id} owner={Owner} grid=({Row},{Col}) power={Power} remainingBombs={Remain}",
                        elapsed, auditLabel, audit.BombId, audit.OwnerSlot, audit.Row, audit.Col, audit.Power,
                        Sim.ActiveBombCount);
                }

                Logger?.LogDebug(
                    "[BattleAudit][op138] +{Elapsed}ms {Label} 波次消块: bombs=[{Ids}] destroyed=[{Boxes}] remainingBombs={Remain}",
                    elapsed, auditLabel, string.Join(",", explodedAudits.Select(a => a.BombId)),
                    string.Join(",", waveDestroyedBoxes ?? []), Sim.ActiveBombCount);
            }
        }
    }

    /// <summary>
    /// 局内飞机空投（C→S op 132 → 一包 S→C op 172 MapEventSync，整房广播）。
    /// 客户端按 op 175 时间轴自己驱动飞机、挑好落点后只发包、本地不生成道具；
    /// 落物写在 op 172 条目里，飞机飞越落点列时客户端本地落地。条目按 dropRow 升序
    /// （第一条 row 决定起飞高度）。服务端按地板+空格口径预筛并登记棋盘（Bot 寻道具依赖）。
    /// 只认房主连接：每个真人客户端都在本地跑同一套飞机时间轴，都受理会双倍空投。
    /// </summary>
    /// <returns>真正投下去的件数（便于测试/调试）。</returns>
    public int OnAirplaneDrop(ClientSession client, int sessionA, int themeId, IReadOnlyList<AirplaneDropTarget> targets)
    {
        AssertInEventLoop();
        if (IsDestroyed || GameOverSent)
        {
            return 0;
        }

        if (!IsActiveClient(client))
        {
            return 0;
        }

        var host = _hostClientProvider();
        if (!ReferenceEquals(host, client))
        {
            Logger?.LogDebug("[BattleSession] op132 来自非房主连接, 忽略 (房主={Host})", host?.PlayerId);
            return 0;
        }

        var now = NowMs();
        var accepted = targets
            .Where(t => BattleAttrCatalog.ItemSpec(t.ItemType) is not null && IsAirplaneDropCellFree(t.Row, t.Col))
            .ToArray();
        if (accepted.Length != targets.Count)
        {
            Logger?.LogDebug("[BattleSession] op132 空投: {Dropped} 件非法道具/占格, 丢弃", targets.Count - accepted.Length);
        }

        if (accepted.Length == 0)
        {
            return 0;
        }

        // 逐件分配动态序号并登记棋盘；只有登记成功的才进 op172 条目（客户端按条目落地）。
        var entries = new List<MapEventEntry>();
        foreach (var target in accepted)
        {
            var seq = AllocateDynamicItemSeq();
            if (!Sim.Board.AddGroundItem(seq, target.Row, target.Col, target.ItemType, now))
            {
                continue;
            }

            entries.Add(new MapEventEntry(target.ItemType, seq, target.Row, target.Col));
        }

        if (entries.Count == 0)
        {
            return 0;
        }

        // 第一条条目的 row 同时是起飞高度（40*row-40），升序排让飞机走最高的那行。
        var ordered = entries.OrderBy(e => e.DropRow).ToArray();
        Broadcast(new MapEventSyncPacket(
            SessionA: sessionA,
            ThemeId: themeId,
            EventId: BattleContext.AirplaneEventId,
            // CGameClock 时钟基准必须与 op 136 完全一致；客户端会反减回去。
            TimeMs: GameClockBaseMs + (int)(now - _matchStartTimeMs),
            Entries: ordered));
        Logger?.LogDebug(
            "[BattleSession] 飞机空投 {Count} 件 → S→C op172(条目={Entries})",
            ordered.Length,
            string.Join(",", ordered.Select(e => $"{e.ItemType}#{e.ItemSeq}@({e.DropRow},{e.DropCol})")));
        return ordered.Length;
    }

    // 对齐客户端 sub_56133D(map, row, col, 1, 0)：地板、无方块、无地面道具、无地面障碍。
    private bool IsAirplaneDropCellFree(int row, int col) =>
        Sim.Board.InBounds(row, col) &&
        Sim.Board.IsWalkable(row, col) &&
        Sim.Board.ItemSeqAt(row, col) < 0 &&
        Sim.Board.ObstacleTypeAt(row, col) < 0;

    // 完全相同的推箱动作（同 boxSeq + 同 src/dst）在去重窗口内只广播一次：客户端待确认队列会帧级重发，
    // 同一 src→dst 广播第二次必然校验失败并回滚上报；窗口有限以便漏包后玩家再推能自愈。
    /// <returns>是否真的广播了（重复上报不广播，便于测试/调试）。</returns>
    public bool OnMovableBoxPush(int boxSeq, int gridX, int gridY, int targetX, int targetY, int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return false;
        }

        // boxSeq/末尾字节都是原样字段，只做宽度兜底，不做语义过滤。
        if (boxSeq is < 0 or > 0xFFFF || slotId is < 0 or > 0xFF)
        {
            return false;
        }

        var now = NowMs();
        var next = new MovableBoxState(gridX, gridY, targetX, targetY, slotId);
        if (_movableBoxes.TryGetValue(boxSeq, out var prev) && prev == next &&
            now - _movableBoxSentAt.GetValueOrDefault(boxSeq) < Config.MovableBoxDedupeWindowMs)
        {
            return false;
        }

        _movableBoxes[boxSeq] = next;
        _movableBoxSentAt[boxSeq] = now;
        var slideUntil = Sim.Config.BoxSlideMs > 0L ? now + Sim.Config.BoxSlideMs : 0L;
        Sim.OnBoxMoved(
            fromRow: gridX,
            fromCol: gridY,
            toRow: targetX,
            toCol: targetY,
            slideUntilMs: slideUntil,
            explicitBoxSeq: boxSeq);

        // 广播给所有客户端（含推箱者本人）：推箱者自己也需要这一包才会看到箱子动
        Broadcast(new MovableBoxMovePacket(boxSeq, gridX, gridY, targetX, targetY, slotId));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op142] +{Elapsed}ms 推箱广播: slot={Slot} boxSeq={Seq} ({Gx},{Gy})->({Tx},{Ty})",
                ElapsedAuditMs(now), slotId, boxSeq, gridX, gridY, targetX, targetY);
        }

        return true;
    }

    public MovableBoxState? MovableBoxStateOf(int boxSeq) =>
        _movableBoxes.TryGetValue(boxSeq, out var state) ? state : null;

    // C→S op 124 电钻 → S→C op 156 DrillResult 回显：必须原样回放给所有人（含使用者），
    // 否则谁也不会看到方块消失。槽位/坐标越界直接丢（客户端会整包丢弃）。不做去重（按键一次发一次）。
    public bool OnDrill(int gridX, int gridY, int slotId, int action)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return false;
        }

        if (slotId < 0 || slotId >= SlotStates.Length)
        {
            if (DebugMode)
            {
                Logger?.LogDebug("[BattleSession] op124 电钻: 非法槽位 slot={Slot}, 丢弃", slotId);
            }

            return false;
        }

        if (!Sim.Board.InBounds(gridX, gridY))
        {
            if (DebugMode)
            {
                Logger?.LogDebug("[BattleSession] op124 电钻: 坐标越界 ({Gx},{Gy}), 丢弃", gridX, gridY);
            }

            return false;
        }

        Sim.OnDrill(row: gridX, col: gridY, nowMs: NowMs());
        if (DebugMode)
        {
            MarkDestroyedBoxCell(gridX, gridY);
        }

        Broadcast(new DrillResultPacket(gridX, gridY, slotId, action));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleSession] 电钻 slot={Slot} grid=({Gx},{Gy}) dir={Action} | 已广播 S→C op156",
                slotId, gridX, gridY, action);
        }

        return true;
    }

    /// <returns>是否真的广播了（重复上报不广播，便于测试/调试）。</returns>
    public bool OnBombMove(int slotId, int kind, int bombId, int fromX, int fromY, int toX, int toY, int moveDuration)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return false;
        }

        var now = NowMs();
        var next = new BombMoveState(kind, bombId, fromX, fromY, toX, toY);
        if (_bombMoves.TryGetValue(bombId, out var prev) && prev == next &&
            now - _bombMoveSentAt.GetValueOrDefault(bombId) < Config.BombMoveDedupeWindowMs)
        {
            return false;
        }

        // 更新服务端水泡状态：滑行期间暂停倒计时，到点后续 2s 再引爆；
        // 直线滑行踢泡（kind 4..7）若途经固定钉子格，截断落点至首个钉子格并按比例缩放耗时（对齐 sub_459C69）。
        var simToRow = toX;
        var simToCol = toY;
        var simDurationMs = (long)moveDuration;
        if (kind is >= 4 and <= 7)
        {
            var hitPacked = Sim.Board.FindFirstPinTileOnRay(fromX, fromY, toX, toY);
            if (hitPacked >= 0)
            {
                var pinRow = hitPacked >> 16;
                var pinCol = hitPacked & 0xFFFF;
                var totalSteps = Math.Max(Math.Max(Math.Abs(toX - fromX), Math.Abs(toY - fromY)), 1);
                var hitSteps = Math.Max(Math.Abs(pinRow - fromX), Math.Abs(pinCol - fromY));
                simToRow = pinRow;
                simToCol = pinCol;
                simDurationMs = Math.Max((long)moveDuration, 0L) * hitSteps / totalSteps;
            }
        }

        // 服务端水泡已过期或已被提前移除时不得广播 op 141，否则迟到的踢泡包会把客户端水泡
        // 重新打回未激活态，导致紧随其后的 state=0 引爆失效。
        if (!Sim.MoveBomb(bombId: bombId, toRow: simToRow, toCol: simToCol, moveDurationMs: simDurationMs, nowMs: now))
        {
            return false;
        }

        _bombMoves[bombId] = next;
        _bombMoveSentAt[bombId] = now;

        // 回显 = op 107 前 7 字节原样（action = kind，4..7 滑行 / 0..3 抛掷）。
        Broadcast(new BombKickThrowPacket(
            SlotId: slotId,
            BombId: bombId,
            X: toX,
            Y: toY,
            OldX: fromX,
            OldY: fromY,
            Action: kind));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op141] +{Elapsed}ms 踢/抛水泡广播: slot={Slot} bombId={Id} kind={Kind} ({Fx},{Fy})->({Tx},{Ty}) dur={Dur}ms",
                ElapsedAuditMs(now), slotId, bombId, kind, fromX, fromY, toX, toY, moveDuration);
        }

        return true;
    }

    public BombMoveState? BombMoveStateOf(int bombId) =>
        _bombMoves.TryGetValue(bombId, out var state) ? state : null;

    // C→S op 108 对象命中上报 → S→C op138 SetBombState(state=0) 引爆。
    // 飞镖命中与水泡本地早爆共用同一结构；无论 delayMs 大小都必须向全体（含发送者）广播 state=0，
    // 这是客户端解锁水泡槽位的唯一正常路径。查找先按 id 精确匹配，未命中再按格子兜底；
    // 找到后立刻移除并取消落地激活排程，既去重也防 tick 二次广播。
    /// <param name="broadcast">false = 只改服务端状态，供单元测试使用，不排程广播。</param>
    /// <returns>是否真的引爆了一颗水泡（重复上报 / 命中格无泡都返回 false）。</returns>
    public bool OnBombHit(int targetObjectId, int gridX, int gridY, int delayMs, bool broadcast = true)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return false;
        }

        if (!Sim.Board.InBounds(gridX, gridY))
        {
            return false;
        }

        var bomb = Sim.RemoveBombByIdOrCell(targetObjectId, gridX, gridY);
        if (bomb is null)
        {
            if (DebugMode)
            {
                var known = string.Join(", ", Enumerable.Range(0, Sim.ActiveBombCount)
                    .Select(i => Sim.ActiveBombAt(i))
                    .Select(b => $"id={b.Id}@({b.GridRow},{b.GridCol})"));
                Logger?.LogDebug(
                    "[BattleSession] op108 hit -> no bomb at ({Gx},{Gy}) objId={Obj} delay={Delay}ms bombs=[{Known}]",
                    gridX, gridY, targetObjectId, delayMs, known);
            }

            return false;
        }

        var hadPendingActivation = false;
        if (_launchedBombActivations.Remove(bomb.Id, out var pendingActivation))
        {
            pendingActivation.Dispose();
            hadPendingActivation = true;
        }

        // 滑行中/尚未激活的发射泡在客户端处于未激活态，必须先于 state=0 补发 state=1。
        // 例外：已被截停在固定钉子格时绝不能补 state=1（会把其他客户端的飞行泡瞬移到未截断落点）。
        var hitPinTile = Sim.Board.IsPinTileAt(bomb.GridRow, bomb.GridCol);
        var needsActivationBeforeDetonation = (bomb.IsMoving || hadPendingActivation) && !hitPinTile;

        var delay = Math.Clamp((long)delayMs, 0L, Config.DartDetonationMaxDelayMs);
        _dartDetonations[bomb.Id] = new DartDetonation(bomb.Id, targetObjectId, gridX, gridY, delayMs);

        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleSession] op108 hit -> detonate bomb={Id} grid=({Gx},{Gy}) objId={Obj} delay={Delay}ms",
                bomb.Id, gridX, gridY, targetObjectId, delay);
        }

        if (broadcast)
        {
            var packet = new SetBombStatePacket(bomb.Id, State: 0);
            if (delay == 0L)
            {
                if (needsActivationBeforeDetonation)
                {
                    Broadcast(new SetBombStatePacket(bomb.Id, State: 1));
                }

                Broadcast(packet);
                ExplodeBombWithAudit(bomb.Id, bomb.OwnerSlotId, bomb.GridRow, bomb.GridCol, bomb.Power, "op108_immediate");
            }
            else
            {
                IDisposable? scheduled = null;
                scheduled = _game.Executor.Schedule(TimeSpan.FromMilliseconds(delay), () =>
                {
                    if (scheduled is not null)
                    {
                        _dartDetonationFutures.Remove(scheduled);
                    }

                    if (IsDestroyed)
                    {
                        return;
                    }

                    if (needsActivationBeforeDetonation)
                    {
                        Broadcast(new SetBombStatePacket(bomb.Id, State: 1));
                    }

                    Broadcast(packet);
                    ExplodeBombWithAudit(
                        bomb.Id, bomb.OwnerSlotId, bomb.GridRow, bomb.GridCol, bomb.Power, $"op108_delay_{delay}ms");
                });
                _dartDetonationFutures.Add(scheduled);
            }
        }

        return true;
    }

    private void ExplodeBombWithAudit(int bombId, int ownerSlotId, int row, int col, int power, string reason)
    {
        var now = NowMs();
        var seedAudit = DebugMode ? new BombExplosionAudit(bombId, ownerSlotId, row, col, power) : null;
        RunBombPhase(now, $"{reason} 广播引爆", sink => Sim.ExplodeAt(
            centerRow: row,
            centerCol: col,
            power: power,
            nowMs: now,
            ownerSlotId: ownerSlotId,
            sink: sink,
            applyChain: true), seedAudit);
    }

    public DartDetonation? DartDetonationStateOf(int bombId) =>
        _dartDetonations.TryGetValue(bombId, out var state) ? state : null;

    // 遥控水泡手动引爆（C→S op 106 bombFlags & 0x40）：客户端触发包尚无确凿证据，
    // 这里只实现「挂起引信 + 服务端可引爆的内部接口」，不猜包硬编码触发；调试命令 !detonate 可调通整条链路。
    // 引爆时先移除水泡防二次引爆；放下者阵亡/断线后遥控泡滞留到对局结束（官方行为待验证）。

    /// <summary>该槽位是否还有未引爆的遥控水泡。</summary>
    public bool HasPendingRemoteBomb(int slotId)
    {
        AssertInEventLoop();
        return !IsDestroyed && PendingRemoteBomb(slotId) is not null;
    }

    // 该槽位最先放下的遥控水泡（池内顺序即放下顺序），没有返回 null。
    private SimBomb? PendingRemoteBomb(int slotId)
    {
        for (var i = 0; i < Sim.ActiveBombCount; i++)
        {
            var bomb = Sim.ActiveBombAt(i);
            if (bomb.Active && bomb.IsRemote && bomb.OwnerSlotId == slotId && bomb.State != 0)
            {
                return bomb;
            }
        }

        return null;
    }

    /// <summary>
    /// 手动引爆该槽位最先放下的遥控水泡（一次一颗；多颗时下一次触发再炸下一颗）。
    /// 立即广播 op 138 state=0 并走与 OnBombHit 相同的仿真爆炸链路。
    /// </summary>
    /// <param name="broadcast">false = 只改服务端状态，不广播不跑爆炸链路（单元测试用）。</param>
    /// <returns>是否真的引爆了一颗水泡；无待引爆遥控泡、已结算、已销毁时返回 false。</returns>
    public bool DetonateRemoteBomb(int slotId, bool broadcast = true)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return false;
        }

        if (slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        var bomb = PendingRemoteBomb(slotId);
        return bomb is not null && DetonateBombNow(bomb, "remote_manual", broadcast);
    }

    // 立即引爆一颗水泡的通用路径：先从仿真池移除（防二次引爆），取消落地激活排程，
    // 再广播 op 138 state=0 并跑仿真爆炸链路。
    private bool DetonateBombNow(SimBomb bomb, string reason, bool broadcast)
    {
        var removed = Sim.RemoveBombByIdOrCell(bomb.Id, bomb.GridRow, bomb.GridCol);
        if (removed is null)
        {
            return false;
        }

        var hadPendingActivation = false;
        if (_launchedBombActivations.Remove(removed.Id, out var pendingActivation))
        {
            pendingActivation.Dispose();
            hadPendingActivation = true;
        }

        // 滑行中 / 未激活的泡在客户端处于未激活态，须先补 state=1 再 state=0；钉子格例外同 OnBombHit。
        var hitPinTile = Sim.Board.IsPinTileAt(removed.GridRow, removed.GridCol);
        var needsActivationBeforeDetonation = (removed.IsMoving || hadPendingActivation) && !hitPinTile;
        if (broadcast)
        {
            if (needsActivationBeforeDetonation)
            {
                Broadcast(new SetBombStatePacket(removed.Id, State: 1));
            }

            Broadcast(new SetBombStatePacket(removed.Id, State: 0));
            ExplodeBombWithAudit(removed.Id, removed.OwnerSlotId, removed.GridRow, removed.GridCol, removed.Power, reason);
        }

        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleSession] {Reason} detonate bomb={Id} owner={Owner} grid=({Row},{Col})",
                reason, removed.Id, removed.OwnerSlotId, removed.GridRow, removed.GridCol);
        }

        return true;
    }

    // 角色死亡上报（C→S op 154 action=5）只对真人成立：AI 的 m_selfidx 恒 -1，杀光 AI 时一个 action=5 都不会来，
    // 「玩家赢」靠 OnLastTeamStanding（op112 action=0x60）；这里处理玩家自己阵亡与多真人房。
    // 结算按阵营存活统计：双方同灭平局、任意一方全灭另一方胜；结算包延迟下发，缓冲期内同灭升级平局。

    /// <summary>
    /// 对局中真人断线（TCP 断开）或退出房间：按死亡处理，避免幽灵槽让对局无法结算。
    /// 已死亡 / 非真人 / 非进行中对局时无操作。
    /// </summary>
    public void OnHumanDisconnect(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state?.Actor is not BattleActor.Human human)
        {
            return;
        }

        Logger?.LogInformation("[Battle] 真人断线判负 slot={Slot} userId={UserId}", slotId, human.UserId);
        OnBomberDie(slotId);
    }

    public void OnBomberDie(int slotId)
    {
        AssertInEventLoop();
        if (Monster?.IsTransitioningOrLoading == true)
        {
            return;
        }

        if (slotId < 0 || slotId >= SlotStates.Length)
        {
            return;
        }

        if (CurrentPhase != Phase.Running || _resultDispatched)
        {
            return;
        }

        // 只有「参战且存活」的槽位才接受阵亡上报（sim.KillActor 统一幂等守卫）：
        // 已死亡重复上报与空槽错位上报都忽略，绝不能给没有 bomber 的槽位发 op 159。
        if (!Sim.KillActor(slotId, killerSlotId: -1, sink: null))
        {
            return;
        }

        OnSimActorDied(slotId);
    }

    /// <summary>
    /// 处理已由 sim.KillActor 完成置死的槽位：广播阵亡包（op 159 + op 146 state=4/5）并触发胜负判定。
    /// 由外部死亡上报与 Bot 仿真事件回调共用，避免回调重入命中存活守卫。
    /// </summary>
    internal void OnSimActorDied(int slotId, int killerSlotId = -1)
    {
        AssertInEventLoop();
        if (IsDestroyed || Monster?.IsTransitioningOrLoading == true)
        {
            return;
        }

        if (slotId < 0 || slotId >= SlotStates.Length)
        {
            return;
        }

        if (CurrentPhase != Phase.Running || _resultDispatched)
        {
            return;
        }

        var slot = SlotStates[slotId];
        var drops = Sim.DrainDeathDrops(slotId);

        // 阵亡广播两条包配合，顺序必须先 159 再 146（146 会把 bomber 摘掉，之后 159 会提前返回）：
        // Human/ServerBot 有爆落发 state=4、无爆落发 state=5；ClientAi 永远 state=5，
        // 爆落改用 op295 DynamicItemDrop（sourceX/Y 取落点格中心）。
        Broadcast(new BomberDiePacket(slotId));
        if (slot.Actor is BattleActor.ClientAi)
        {
            Broadcast(new BomberDeathListPacket([slotId], HeaderSlot: slotId));
            foreach (var drop in drops)
            {
                Broadcast(new DynamicItemDropPacket(
                    ItemId: drop.ItemType,
                    SourceX: drop.Col * global::BnbEmu.Server.Game.Sim.SimConfig.CellPx + global::BnbEmu.Server.Game.Sim.SimConfig.CellPx / 2,
                    SourceY: drop.Row * global::BnbEmu.Server.Game.Sim.SimConfig.CellPx + global::BnbEmu.Server.Game.Sim.SimConfig.CellPx - 1,
                    Drops: [new ItemDropEntry(drop.ItemSeq, drop.Row, drop.Col)]));
            }
        }
        else if (drops.Count == 0)
        {
            Broadcast(new BomberDeathListPacket([slotId], HeaderSlot: slotId));
        }
        else
        {
            var (dropX, dropY) = ResolveDeathPixel(slot, slotId);
            Broadcast(new BomberDeathDropPacket(
                SlotId: slotId,
                X: dropX,
                Y: dropY,
                KillerSlot: killerSlotId,
                Drops: drops.Select(d => new ItemDropEntry(d.ItemSeq, d.Row, d.Col)).ToArray()));
        }

        var actorLabel = slot.Actor switch
        {
            BattleActor.Human => "人类",
            BattleActor.ServerBot => "PvP-Bot",
            BattleActor.ClientAi => "客户端AI",
            _ => "空槽",
        };
        var aliveTeams = SlotStates.Where(s => s.HasSeat && s.IsAlive)
            .GroupBy(s => s.TeamId)
            .Select(g => $"{g.Key}:[{string.Join(",", g.Select(s => s.SlotId))}]");
        Logger?.LogInformation(
            "[BattleSession] BomberDie slot={Slot} ({Label}, team={Team}) | 存活阵营={Alive}{Drops}",
            slotId, actorLabel, slot.TeamId, string.Join(" ", aliveTeams),
            drops.Count == 0 ? "" : $" | 爆落={drops.Count}件");

        FinishMatchIfDecided();
    }

    private (int X, int Y) ResolveDeathPixel(BattleSlotState slot, int slotId)
    {
        if (slot.PosX > 0 || slot.PosY > 0)
        {
            return (slot.PosX, slot.PosY);
        }

        if (Sim.Board.InBounds(slot.GridX, slot.GridY))
        {
            return (slot.GridY * global::BnbEmu.Server.Game.Sim.SimConfig.CellPx, slot.GridX * global::BnbEmu.Server.Game.Sim.SimConfig.CellPx + global::BnbEmu.Server.Game.Sim.SimConfig.CellPx - 1);
        }

        return global::BnbEmu.Server.Game.Sim.SimConfig.DefaultSpawnPixel(slotId);
    }

    public void OnLastTeamStanding(int slotId)
    {
        AssertInEventLoop();
        // 怪物模式胜负完全由怪物通关目标决定，不走客户端「只剩一队」（否则 2P 开局即误判胜利）
        if (Monster is not null)
        {
            return;
        }

        if (slotId < 0 || slotId >= SlotStates.Length)
        {
            return;
        }

        if (CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        // 单座位房客户端从第一帧就会满足「只剩一队」，那不是胜负而是没对手
        if (ActiveSlotCount < 2)
        {
            return;
        }

        var winner = SlotStates[slotId];
        if (!winner.HasSeat)
        {
            return;
        }

        var winnerTeam = winner.TeamId;
        // 落败阵营一律补记 Dead，让 matchState 与服务端认知一致
        foreach (var state in SlotStates)
        {
            if (state.HasSeat && state.TeamId != winnerTeam)
            {
                state.MatchState = SlotMatchState.Dead;
                state.IsTrapped = false;
                state.TrappedUntilMs = 0L;
            }
        }

        // action=0x60 每帧重发，这里靠 GameOverSent 去重
        EmitMatchResult(new MatchOutcome.TeamWin(winnerTeam), slotId, MatchEndTrigger.LastTeamStanding);
    }

    /// <summary>对局超时：普通/练习判平局，怪物模式判失败。</summary>
    public void OnMatchTimeout()
    {
        AssertInEventLoop();
        if (CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        if (Monster?.IsTransitioningOrLoading == true)
        {
            return;
        }

        MatchOutcome timeoutOutcome = Monster is not null
            ? new MatchOutcome.TeamWin(GameResultPacket.WinnerTeamAi)
            : new MatchOutcome.Draw();
        EmitMatchResult(timeoutOutcome, -1, MatchEndTrigger.Timeout, $"对局超时({Config.Sim.MatchTimeoutMs}ms)");
    }

    // 统一按阵营统计存活方：多阵营剩 1 队该队胜、剩 0 队平局（缓冲期内同灭升级平局）；
    // 单阵营（如怪物模式）全灭判 AI 胜，否则继续。
    private void FinishMatchIfDecided()
    {
        if (CurrentPhase != Phase.Running || _resultDispatched)
        {
            return;
        }

        var seated = SlotStates.Where(s => s.HasSeat).ToArray();
        if (seated.Length == 0)
        {
            return;
        }

        var allTeams = seated.Select(s => s.TeamId).Distinct().ToArray();
        var aliveByTeam = seated.Where(s => s.IsAlive).GroupBy(s => s.TeamId).ToArray();

        MatchOutcome outcome;
        int winnerSlot;
        if (allTeams.Length <= 1)
        {
            if (aliveByTeam.Length > 0)
            {
                return;
            }

            outcome = new MatchOutcome.TeamWin(GameResultPacket.WinnerTeamAi);
            winnerSlot = -1;
        }
        else if (aliveByTeam.Length == 0)
        {
            outcome = new MatchOutcome.Draw();
            winnerSlot = -1;
        }
        else if (aliveByTeam.Length == 1)
        {
            var group = aliveByTeam[0];
            outcome = new MatchOutcome.TeamWin(group.Key);
            winnerSlot = group.First().SlotId;
        }
        else
        {
            return; // 至少还有两支队伍存活，继续打
        }

        if (!GameOverSent)
        {
            var detail = "存活阵营=" + string.Join(" ",
                aliveByTeam.Select(g => $"{g.Key}:[{string.Join(",", g.Select(s => s.SlotId))}]"));
            EmitMatchResult(outcome, winnerSlot, MatchEndTrigger.DeathReport, detail);
        }
        else if (_pendingTrigger == MatchEndTrigger.DeathReport && outcome is MatchOutcome.Draw)
        {
            // 在结算动画缓冲期内另一阵营也全灭，由单方胜负升级为平局
            _pendingOutcome = new MatchOutcome.Draw();
            Logger?.LogInformation("[BattleSession] 双方同时全灭，结算结果升级为平局");
        }
    }

    private void EmitMatchResult(MatchOutcome outcome, int winnerSlot, MatchEndTrigger trigger, string detail = "")
    {
        if (CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        GameOverSent = true;
        _pendingOutcome = outcome;
        _pendingTrigger = trigger;

        var outcomeLabel = outcome is MatchOutcome.TeamWin win ? $"阵营 {win.TeamId} 胜" : "平局";
        Logger?.LogInformation(
            "[BattleSession] 对局结束: {Outcome} | winnerSlot={Winner}{Detail}",
            outcomeLabel, winnerSlot, detail.Length == 0 ? "" : $" | {detail}");

        _gameOverFuture = _game.Executor.Schedule(
            TimeSpan.FromMilliseconds(Config.Sim.GameOverDelayMs),
            () =>
            {
                if (CurrentPhase == Phase.Destroyed || _resultDispatched)
                {
                    return;
                }

                _resultDispatched = true;
                CurrentPhase = Phase.ResultDispatched;
                var finalOutcome = _pendingOutcome ?? outcome;
                var settlement = _onMatchFinished(finalOutcome);
                var missionClear = trigger == MatchEndTrigger.MonsterClear &&
                    finalOutcome is MatchOutcome.TeamWin finalWin && finalWin.TeamId == GameResultPacket.WinnerTeamHuman;
                Broadcast(
                    new InitGameResultPacket(Mode: 0, MapId: 0),
                    BuildGameResultPacket(finalOutcome, settlement, delayMs: 2000, missionClear: missionClear));
                // 结算后停掉对局主循环（水泡倒计时），与客户端离开棋盘同步
                StopSimulation();
                // 结果窗弹出 ≠ 对局结束：必须由服务端补 op 155 客户端才会回房间。
                // ResultReturnDelayMs < 0 = 关闭自动回房（由测试/调试手动触发）。
                if (Config.ResultReturnDelayMs >= 0L && !IsDestroyed)
                {
                    _backToRoomFuture = _game.Executor.Schedule(
                        TimeSpan.FromMilliseconds(Config.ResultReturnDelayMs),
                        () =>
                        {
                            if (!IsDestroyed)
                            {
                                _onReturnToRoom(this);
                            }
                        });
                }
            });
    }

    /// <summary>抢占本局回房发送权（避免自动定时回房与手动触发重发）。</summary>
    internal bool ClaimBackToRoom(bool force)
    {
        AssertInEventLoop();
        if (CurrentPhase == Phase.Destroyed)
        {
            return false;
        }

        if (_backSent && !force)
        {
            return false;
        }

        _backSent = true;
        return true;
    }

    /// <summary>
    /// 调试专用：只广播 op159 BomberDie，不改 matchState、不触发结算。
    /// 对局中聊天框输入 !die &lt;slot&gt; 触发（仅 debugMode）。
    /// </summary>
    public void DebugBroadcastBomberDie(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return;
        }

        Logger?.LogDebug("[BattleSession][debug] 手动广播 BomberDie slot={Slot}", slotId);
        Broadcast(new BomberDiePacket(slotId));
    }

    /// <summary>
    /// 广播 op 146 SetBomberState：局内 bomber 事件伞（state 表见 BomberState）。
    /// 调试入口聊天框 st &lt;state&gt; &lt;slot&gt; [x y]（仅 debugMode），没有自动调用点。
    /// </summary>
    public void SetBomberState(int slotId, int state, int x = 0, int y = 0, int saverSlot = -1)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return;
        }

        Broadcast(new SetBomberStatePacket(slotId, state, x, y, saverSlot));
        Logger?.LogDebug(
            "[BattleSession] SetBomberState slot={Slot} state={State} x={X} y={Y}{Saver}",
            slotId, state, x, y, saverSlot >= 0 ? $" saver={saverSlot}" : "");
    }

    /// <summary>
    /// 把某个槽位的 bomber 装进泡泡（op146 state 2）。必须传目标当前坐标：
    /// state 2 第一步就设位置，传 0,0 会把角色瞬移到地图左上角。坐标未知时拒绝下发。
    /// </summary>
    /// <returns>是否真的发出了包。</returns>
    public bool TrapBomber(int slotId, int x = -1, int y = -1)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        if (x < 0 || y < 0)
        {
            Logger?.LogWarning("[BattleSession] 无法困住 slot={Slot}: 没有坐标", slotId);
            return false;
        }

        Broadcast(new SetBomberStatePacket(slotId, BomberState.Trapped, x, y));
        Logger?.LogDebug("[BattleSession] 困住 slot={Slot}: state=2 x={X} y={Y}", slotId, x, y);
        return true;
    }

    /// <summary>让骑乘中的槽位受击下马（op146 state=1），进入约 50 帧脱骑无敌。</summary>
    public bool DismountBomber(int slotId, int x = -1, int y = -1)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        if (x < 0 || y < 0)
        {
            Logger?.LogWarning("[BattleSession] 无法下马 slot={Slot}: 没有坐标", slotId);
            return false;
        }

        Broadcast(new SetBomberStatePacket(slotId, BomberState.Dismount, x, y));
        Logger?.LogDebug("[BattleSession] 下马 slot={Slot}: state=1 x={X} y={Y}", slotId, x, y);
        return true;
    }

    /// <summary>
    /// 让某个槽位从泡泡里出来：state 12（默认）脱困但不改坐标；传 saverSlot 走 state 3「被救」，
    /// 必须带坐标否则退回 state 12。
    /// </summary>
    /// <returns>是否真的发出了包。</returns>
    public bool FreeBomber(int slotId, int saverSlot = -1, int x = -1, int y = -1)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        if (saverSlot < 0)
        {
            Broadcast(new SetBomberStatePacket(slotId, BomberState.Free));
            Logger?.LogDebug("[BattleSession] 脱困 slot={Slot}: state=12", slotId);
            return true;
        }

        if (x < 0 || y < 0)
        {
            Logger?.LogWarning("[BattleSession] 无法用 state 3 救下 slot={Slot}: 没有坐标, 退回 state 12", slotId);
            Broadcast(new SetBomberStatePacket(slotId, BomberState.Free));
            return true;
        }

        Broadcast(new SetBomberStatePacket(slotId, BomberState.Saved, x, y, saverSlot));
        Logger?.LogDebug(
            "[BattleSession] SetBomberState slot={Slot} state={State}(被救) x={X} y={Y} saver={Saver}",
            slotId, BomberState.Saved, x, y, saverSlot);
        return true;
    }

    /// <summary>广播「死亡名单」（op146 state=5）。调试入口聊天框 !kill（仅 debugMode），没有自动调用点。</summary>
    public void BroadcastDeathList(IReadOnlyList<int> slotIds, bool debug = false)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        var valid = slotIds.Where(id => id >= 0 && id < SlotStates.Length && SlotStates[id].HasSeat).ToArray();
        if (valid.Length == 0)
        {
            return;
        }

        // 通用头指向名单第一个槽：客户端判空在摘除之前，此刻它一定还在。
        Broadcast(new BomberDeathListPacket(valid, HeaderSlot: valid[0]));
        Logger?.LogDebug(
            "[BattleSession] BomberDeathList slots=[{Slots}]{Debug}",
            string.Join(",", valid), debug ? " (debug)" : "");
    }

    /// <summary>
    /// 把某个已阵亡的槽位拉回场上（op 160 ReviveBomber 入口）。
    /// 目前没有任何调用点：给「复活币」类道具预留的基础设施，接入时需补道具校验/扣道具/复活位置保护期。
    /// </summary>
    /// <returns>true 表示确实下发了复活的 160 包。</returns>
    public bool ReviveBomber(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (CurrentPhase != Phase.Running || GameOverSent)
        {
            return false; // 已经结算，复活没有意义
        }

        if (!Sim.ReviveActor(slotId))
        {
            return false; // 空槽或存活槽无法复活
        }

        Broadcast(new ReviveBomberPacket(slotId));
        Logger?.LogInformation("[BattleSession] ReviveBomber slot={Slot}", slotId);
        return true;
    }

    public bool LaunchedBombActivationPending(int bombId) => _launchedBombActivations.ContainsKey(bombId);

    /// <summary>排程延时激活；到点由 ActivateLaunchedBomb 检查水泡是否还活着再决定发不发。</summary>
    public void ScheduleLaunchedBombActivation(int bombId)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        var delay = Math.Max(Config.Sim.LaunchedBombActivationDelayMs, 0L);
        if (_launchedBombActivations.Remove(bombId, out var previous))
        {
            previous.Dispose();
        }

        _launchedBombActivations[bombId] = _game.Executor.Schedule(
            TimeSpan.FromMilliseconds(delay), () => ActivateLaunchedBomb(bombId));
    }

    /// <summary>
    /// 落地激活：下发 op 138 SetBombState(bombId, state=1)。幂等：排程记录被消费掉才执行。
    /// </summary>
    /// <returns>是否真的下发；水泡已被提前引爆时跳过并返回 false。</returns>
    public bool ActivateLaunchedBomb(int bombId)
    {
        AssertInEventLoop();
        if (!_launchedBombActivations.Remove(bombId, out var scheduled))
        {
            return false;
        }

        scheduled.Dispose();
        if (IsDestroyed)
        {
            return false;
        }

        var stillAlive = Sim.FindBombById(bombId) is { State: not 0 };
        if (!stillAlive)
        {
            if (DebugMode)
            {
                Logger?.LogDebug("[BattleSession] launched bomb {Id} 已被提前引爆, 跳过落地激活", bombId);
            }

            return false;
        }

        Broadcast(new SetBombStatePacket(bombId, State: 1));
        if (DebugMode)
        {
            Logger?.LogDebug("[BattleAudit][op138] +{Elapsed}ms 发射泡落地激活: bombId={Id} state=1", ElapsedAuditMs(), bombId);
        }

        return true;
    }

    /// <summary>
    /// 登记坦克发射型水泡（op 106 bombFlags &amp; 0x20）：射线截断/飞行耗时/落地激活状态机在
    /// BattleSimulation.RegisterLaunchedBomb；在线真人路径额外补 op 108 兜底宽限，
    /// 并对未命中钉子的水泡排程延时 op 138 state=1。
    /// </summary>
    public int AddLaunchedBomb(int slotId, int originRow, int originCol, int landingRow, int landingCol, int power = 1)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return -1;
        }

        var id = Sim.AllocateBombId();
        if (id < 0)
        {
            Logger?.LogWarning("[BattleSession] addLaunchedBomb 失败: 无法分配有效 bombId");
            return -1;
        }

        Sim.SyncClock(NowMs());
        var isServerBot = SlotState(slotId)?.Actor is BattleActor.ServerBot;
        var registered = Sim.RegisterLaunchedBomb(
            bombId: id,
            ownerSlotId: slotId,
            originRow: originRow,
            originCol: originCol,
            landingRow: landingRow,
            landingCol: landingCol,
            power: power,
            totalFuseMs: Config.Sim.BombFuseMs,
            activationDelayMs: Config.Sim.LaunchedBombActivationDelayMs,
            pinFallbackMarginMs: isServerBot ? 0L : LaunchedBombPinFallbackMarginMs,
            deferLandingActivationToCaller: !isServerBot);
        if (registered is null)
        {
            Logger?.LogWarning(
                "[BattleSession] addLaunchedBomb 失败: 仿真内核水泡池已满 (count={Count}) id={Id}", Sim.ActiveBombCount, id);
            return -1;
        }

        if (!registered.IsMoving)
        {
            // 真人路径且未命中钉子：等发射动画播完再排程 op 138 state=1 落地激活
            ScheduleLaunchedBombActivation(id);
        }

        return id;
    }

    public int AddBomb(
        int slotId,
        int gridX,
        int gridY,
        bool isSpecial = false,
        int unk = 0,
        int? bombId = null,
        bool broadcastInitialState = true,
        int power = 1,
        bool isRemote = false,
        bool isMoving = false,
        long? fuseMs = null,
        long landingFuseMs = 2000L)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return -1;
        }

        var now = NowMs();
        var fuse = fuseMs ?? Config.Sim.BombFuseMs;
        var id = bombId ?? Sim.AllocateBombId();
        if (id < 0)
        {
            Logger?.LogWarning("[BattleSession] addBomb 失败: 无法分配有效 bombId");
            return -1;
        }

        // 遥控水泡挂起自动引信、永不到期，只等手动引爆；例外：落在钉子格时仍落钉即爆。
        var expireAtOverrideMs = isRemote ? long.MaxValue : now + Math.Max(fuse, 0L);
        var registered = Sim.RegisterBomb(
            bombId: id,
            ownerSlotId: slotId,
            row: gridX,
            col: gridY,
            power: Math.Max(power, 1),
            fuseMs: fuse,
            landingFuseMs: landingFuseMs,
            isMoving: isMoving,
            isRemote: isRemote,
            isSpecial: isSpecial,
            expireAtOverrideMs: expireAtOverrideMs);
        if (registered is null)
        {
            Logger?.LogWarning(
                "[BattleSession] addBomb 失败: 仿真内核水泡池已满 (count={Count}) id={Id}", Sim.ActiveBombCount, id);
            return -1;
        }

        if (broadcastInitialState && !IsDestroyed)
        {
            Broadcast(new SetBombStatePacket(id, State: 1));
        }

        return id;
    }

    public SimBomb? GetBomb(int bombId) => Sim.FindBombById(bombId)?.Copy();

    // ========================================================================
    // 服务端 PvP Bot 与局内 UDP 协作接口
    // ========================================================================

    /// <summary>客户端开局出场动画播完并切入待机态时上报 op 172，解锁 Bot 行动。</summary>
    public void OnIntroFinished()
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running)
        {
            return;
        }

        BotRunner?.UnlockIntro("op172");
    }

    public void OnHumanUdpProbe(IPEndPoint sender)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running)
        {
            return;
        }

        BotRunner?.RespondProbes(NowMs());
    }

    /// <summary>更新真人槽位的最新位置快照（经 Room.Post 串行运行在游戏线程，直接写入 sim 唯一槽位存储）。</summary>
    public void OnHumanUdpMove(int slotId, int posX, int posY, int action)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state?.Actor is not BattleActor.Human)
        {
            return;
        }

        Sim.SyncExternalPose(slotId, posX: posX, posY: posY, action: action);
    }

    /// <summary>客户端上报 op 126 炸毁方块时清除对应障碍格。</summary>
    public void OnBoxDestroyed(int row, int col)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        var serverHadBox = Sim.Board.IsDestructible(row, col);
        Sim.OnBoxDestroyed(row, col);
        if (DebugMode)
        {
            MarkDestroyedBoxCell(row, col);
            Logger?.LogDebug(
                "[BattleAudit][op126] +{Elapsed}ms 客户端消块同步: grid=({Row},{Col}) serverHadBox={Had}",
                ElapsedAuditMs(), row, col, serverHadBox);
        }
    }

    /// <summary>
    /// 处理 op 154 action=4 炸毁方块/障碍与隐藏道具序号上报：
    /// flag==0 方块被炸毁并同步清除地形格（带有效 itemSeq 时登记地面待拾取道具）；
    /// flag==1 地面障碍被炸毁并同步清除障碍物。
    /// </summary>
    public void OnBoxItemSpawnEntry(int itemSeq, int row, int col, int flag, long? nowMs = null)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        var now = nowMs ?? NowMs();
        switch (flag)
        {
            case 0:
            {
                var serverHadBox = Sim.Board.IsDestructible(row, col);
                Sim.OnBoxDestroyed(row, col);
                if (itemSeq >= 0 && itemSeq < 0xFFFF)
                {
                    Sim.Board.OnClientReportedGroundItem(itemSeq: itemSeq, row: row, col: col, nowMs: now);
                }

                if (DebugMode)
                {
                    MarkDestroyedBoxCell(row, col);
                    Logger?.LogDebug(
                        "[BattleAudit][op154:4] +{Elapsed}ms 客户端炸毁方块上报: grid=({Row},{Col}) itemSeq={Seq} serverHadBox={Had}",
                        ElapsedAuditMs(now), row, col, itemSeq, serverHadBox);
                }

                break;
            }
            case 1:
                Sim.Board.RemoveObstacle(row, col);
                if (DebugMode)
                {
                    Logger?.LogDebug(
                        "[BattleAudit][op154:4] +{Elapsed}ms 客户端炸毁障碍上报: grid=({Row},{Col}) itemSeq={Seq}",
                        ElapsedAuditMs(now), row, col, itemSeq);
                }

                break;
        }
    }

    /// <summary>
    /// 统一拾取地面道具入口（真人 op 110 与服务端 Bot 共用）：
    /// 从 sim 棋盘移除、更新槽位战斗属性、广播 op 143 EatItemResult。
    /// </summary>
    public bool EatGroundItem(int slotId, int row, int col, int itemSeq, int itemType)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        var effectiveType = Sim.EatGroundItem(slotId, row, col, itemSeq, itemType);
        var wireItemType = Math.Clamp(effectiveType, 0, 255);
        Broadcast(new EatItemResultPacket(slotId, row, col, itemSeq, wireItemType));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op143] +{Elapsed}ms 拾取道具广播: slot={Slot} grid=({Row},{Col}) seq={Seq} reqType={Req} wireType={Wire}",
                ElapsedAuditMs(), slotId, row, col, itemSeq, itemType, wireItemType);
        }

        return true;
    }

    /// <summary>统一踩地面障碍物入口（真人 op 111 与服务端 Bot 共用）：清障碍并广播 op 144。</summary>
    public bool ConsumeObstacle(int slotId, int row, int col)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        Sim.ConsumeObstacle(slotId, row, col);
        Broadcast(new EatObstacleResultPacket(slotId, row, col));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op144] +{Elapsed}ms 触发障碍广播: slot={Slot} grid=({Row},{Col})",
                ElapsedAuditMs(), slotId, row, col);
        }

        return true;
    }

    /// <summary>同步真人受困上报（op 154 action=2），使服务端 Bot 能感知并救队友或补刀。</summary>
    public void OnHumanTrappedReport(int slotId, long? nowMs = null)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state is null || !state.HasSeat || !state.IsAlive)
        {
            return;
        }

        Sim.SetRiding(slotId, riding: false);
        state.IsTrapped = true;
        state.TrappedUntilMs = (nowMs ?? NowMs()) + Sim.Config.TrappedTimeoutMs;
    }

    /// <summary>同步真人骑乘受击下马（op 112 action=0x10）。</summary>
    public void OnHumanDismount(int slotId, int posX, int posY)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state is null || !state.HasSeat || !state.IsAlive)
        {
            return;
        }

        if (!Sim.DismountActor(slotId, posX, posY, sink: null))
        {
            return;
        }

        if (posX >= 0 && posY >= 0)
        {
            DismountBomber(slotId, posX, posY);
        }
    }

    /// <summary>同步真人脱困/被救上报（op 154 action=3）。</summary>
    public void OnHumanRescuedReport(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state is null)
        {
            return;
        }

        state.IsTrapped = false;
        state.TrappedUntilMs = 0L;
    }

    /// <summary>广播槽位开启护盾（op 146 state=9）。</summary>
    public bool ActivateShield(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        Broadcast(new SetBomberStatePacket(slotId, BomberState.Shield));
        if (DebugMode)
        {
            Logger?.LogDebug("[BattleAudit][op146:9] +{Elapsed}ms 开启护盾: slot={Slot}", ElapsedAuditMs(), slotId);
        }

        return true;
    }

    /// <summary>广播槽位护盾受击缩减/闪烁（op 146 state=10）。</summary>
    public bool BreakShield(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        Broadcast(new SetBomberStatePacket(slotId, BomberState.ShieldEnd));
        if (DebugMode)
        {
            Logger?.LogDebug("[BattleAudit][op146:10] +{Elapsed}ms 护盾受击闪烁: slot={Slot}", ElapsedAuditMs(), slotId);
        }

        return true;
    }

    /// <summary>广播槽位使用弹簧鞋跳跃（op 146 state=8）。</summary>
    public bool SpringJumpBomber(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dir)
    {
        AssertInEventLoop();
        if (IsDestroyed || slotId < 0 || slotId >= SlotStates.Length)
        {
            return false;
        }

        if (!SlotStates[slotId].HasSeat)
        {
            return false;
        }

        if (fromX < 0 || fromY < 0 || !Sim.Board.InBounds(dstRow, dstCol))
        {
            return false;
        }

        Broadcast(new BomberSpringJumpPacket(slotId, fromX, fromY, dstRow, dstCol, jumpCount, dir));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op146:8] +{Elapsed}ms 弹簧鞋跳跃: slot={Slot} from=({Fx},{Fy}) dst=({Row},{Col}) count={Count} dir={Dir}",
                ElapsedAuditMs(), slotId, fromX, fromY, dstRow, dstCol, jumpCount, dir);
        }

        return true;
    }

    /// <summary>广播服务端 Bot 投掷飞镖的视觉动画（op 147）。</summary>
    public void BroadcastBotDartThrown(int slotId, int startX, int startY, int dir, int rangePx)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        Broadcast(new ThrowDartPacket(startX, startY, dir, rangePx));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op147] +{Elapsed}ms Bot发射飞镖: slot={Slot} start=({X},{Y}) dir={Dir} range={Range}px",
                ElapsedAuditMs(), slotId, startX, startY, dir, rangePx);
        }
    }

    /// <summary>真人使用护盾道具上报同步（op 112 action=0x00 且 spec.action == 29）。</summary>
    public void OnHumanShieldActivated(int slotId, int itemType)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state is null || !state.HasSeat || !state.IsAlive || state.IsTrapped)
        {
            return;
        }

        Sim.ActivateExternalShield(slotId, itemType);
    }

    /// <summary>真人护盾受击上报同步（op 112 action=0xA0）。</summary>
    public void OnHumanShieldBroken(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        Sim.BreakExternalShield(slotId);
    }

    /// <summary>真人使用自救针脱困（op 112 action=0x00 且道具为自救针）：清受困态并广播 op 146 state=12。</summary>
    public void OnHumanSelfNeedle(int slotId)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        var state = SlotState(slotId);
        if (state is null || !state.HasSeat || !state.IsAlive || !state.IsTrapped)
        {
            return;
        }

        state.IsTrapped = false;
        state.TrappedUntilMs = 0L;
        FreeBomber(slotId);
    }

    public bool HasActiveBombAt(int row, int col) => Sim.HasActiveBombAt(row, col);

    public int ActiveBombCountForSlot(int slotId) => Sim.ActiveBombCountForSlot(slotId);

    /// <summary>广播服务端 Bot 放泡的 op 139 SetBomberEvent（水泡实体已直接登记于 sim）。</summary>
    public void BroadcastBotBombPlaced(int slotId, int bombId, int gridRow, int gridCol, int power)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        var effectivePower = Math.Clamp(power, 1, 15);
        Broadcast(new SetBomberEventPacket(
            SlotId: slotId,
            OriginGridX: gridRow,
            OriginGridY: gridCol,
            BombToken: bombId,
            BombId: bombId,
            ContextSlot: ContextSlot,
            BombFlags: effectivePower));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op139] +{Elapsed}ms Bot放泡广播: slot={Slot} bombId={Id} grid=({Row},{Col}) power={Power} ctx={Ctx} activeBombs={Bombs}",
                ElapsedAuditMs(), slotId, bombId, gridRow, gridCol, effectivePower, ContextSlot, Sim.ActiveBombCount);
        }
    }

    /// <summary>广播服务端 Bot 推动可移动箱子的 op 142 MovableBoxMove（棋盘位移已由 sim 完成）。</summary>
    public void BroadcastBotBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return;
        }

        if (boxSeq is < 0 or > 0xFFFF || slotId is < 0 or > 0xFF)
        {
            return;
        }

        var now = NowMs();
        _movableBoxes[boxSeq] = new MovableBoxState(fromRow, fromCol, toRow, toCol, slotId);
        _movableBoxSentAt[boxSeq] = now;
        Broadcast(new MovableBoxMovePacket(boxSeq, fromRow, fromCol, toRow, toCol, slotId));
        if (DebugMode)
        {
            Logger?.LogDebug(
                "[BattleAudit][op142] +{Elapsed}ms Bot推箱广播: slot={Slot} boxSeq={Seq} ({Fr},{Fc})->({Tr},{Tc})",
                ElapsedAuditMs(now), slotId, boxSeq, fromRow, fromCol, toRow, toCol);
        }
    }

    /// <summary>
    /// 服务端 Bot 放泡：委托 sim 分配全局唯一 bombId 并登记，然后广播 op 139；
    /// 引信到期由 OnTick 自动广播 op 138 state=0，与真人水泡共用同一状态机。
    /// </summary>
    public int PlaceBotBomb(int slotId, int gridRow, int gridCol, int power = 1, long? nowMs = null)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return -1;
        }

        var state = SlotState(slotId);
        if (state?.Actor is not BattleActor.ServerBot || !state.IsAlive || state.IsTrapped)
        {
            return -1;
        }

        var effectivePower = Math.Clamp(power, 1, 15);
        Sim.SyncClock(nowMs ?? NowMs());
        var bombId = Sim.PlaceBotBomb(slotId: slotId, row: gridRow, col: gridCol, power: effectivePower);
        if (bombId < 0)
        {
            return -1;
        }

        BroadcastBotBombPlaced(slotId, bombId, gridRow, gridCol, effectivePower);
        return bombId;
    }

    /// <summary>将服务端 Bot 置入被水泡困住态并广播 op 146 state=2。</summary>
    public bool TrapBotSlot(int slotId, int x, int y, long? nowMs = null)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return false;
        }

        Sim.SyncClock(nowMs ?? NowMs());
        return Sim.TrapActor(slotId, x: x, y: y, sink: null) && TrapBomber(slotId, x, y);
    }

    /// <summary>友方碰触救起受困服务端 Bot 并广播 op 146 state=3。</summary>
    public bool RescueBotSlot(int slotId, int saverSlot, int x, int y)
    {
        AssertInEventLoop();
        if (IsDestroyed || CurrentPhase != Phase.Running || GameOverSent)
        {
            return false;
        }

        return Sim.RescueActor(slotId, saverSlotId: saverSlot, x: x, y: y, sink: null) &&
               FreeBomber(slotId, saverSlot: saverSlot, x: x, y: y);
    }

    // ========================================================================
    // 地图脚本炮台 (C→S op 133 -> S→C op 139)
    // 炮台泡 bombId 循环计数 600..999，与玩家/Bot 泡（1000..0x5FFF）及怪物泡（0x6000..0x7FFF）隔离。
    // ========================================================================

    private int AllocateScriptBombId()
    {
        var id = _nextScriptBombId;
        _nextScriptBombId = id >= MapScriptBombPacket.MapScriptBombIdLast ? MapScriptBombPacket.MapScriptBombIdFirst : id + 1;
        return id;
    }

    /// <summary>
    /// 地图脚本炮台开火：客户端（op 133）已挑好格子，这里只做落地 + 广播。
    /// 每格注册一颗 slot=8 的泡并广播 op 139（带炮口像素）；不发 op 138 state=1（会截断起飞动画）。
    /// </summary>
    /// <param name="cells">(row, col) 列表，与 op 133 线序一致。</param>
    public void OnMapScriptBombs(
        ClientSession client,
        int mapId,
        int power,
        int sourceX,
        int sourceY,
        int initialState,
        IReadOnlyList<(int Row, int Col)> cells)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return;
        }

        if (!_clientsProvider().Any(c => ReferenceEquals(c, client)))
        {
            return;
        }

        var template = MapCatalog.Of(mapId);
        // 客户端扫描已经过一轮过滤，这里只做越界兜底（个别图不是 15x13）。
        var targets = cells.Distinct().Where(c => template?.ContainsCell(c.Col, c.Row) != false).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var now = NowMs();
        foreach (var (row, col) in targets)
        {
            if (IsDestroyed)
            {
                return;
            }

            var id = AllocateScriptBombId();
            var registered = Sim.RegisterBomb(
                bombId: id,
                ownerSlotId: MapScriptBombPacket.MapScriptSlot,
                row: row,
                col: col,
                power: Math.Max(power, 1),
                fuseMs: Config.Sim.BombFuseMs,
                isMoving: false,
                isRemote: false,
                isSpecial: false,
                expireAtOverrideMs: now + Config.Sim.BombFuseMs);
            if (registered is null)
            {
                Logger?.LogWarning("[BattleSession] onMapScriptBombs 跳过: 仿真内核水泡池已满 id={Id}", id);
                continue;
            }

            Broadcast(new MapScriptBombPacket(
                Power: power,
                BombId: id,
                SourceX: sourceX,
                SourceY: sourceY,
                Row: row,
                Col: col,
                InitialState: initialState,
                ContextSlot: ContextSlot));
            if (DebugMode)
            {
                Logger?.LogDebug(
                    "[BattleAudit][op139] +{Elapsed}ms 脚本炮台放泡: bombId={Id} grid=({Row},{Col}) power={Power} ctx={Ctx}",
                    ElapsedAuditMs(now), id, row, col, power, ContextSlot);
            }
        }
    }

    /// <summary>
    /// 分配 CItemMan 动态道具序号（600..999 环形），供 op 172 / op 183 / op 295 共用。
    /// 跳过仍在棋盘上的序号（客户端把 itemSeq 当实例身份）；池子耗尽则退化为环形覆盖。
    /// </summary>
    internal int AllocateDynamicItemSeq()
    {
        AssertInEventLoop();
        var poolSize = DynamicItemSeqLast - DynamicItemSeqFirst + 1;
        var fallback = -1;
        for (var i = 0; i < poolSize; i++)
        {
            var seq = _nextDynamicItemSeq;
            _nextDynamicItemSeq = seq >= DynamicItemSeqLast ? DynamicItemSeqFirst : seq + 1;
            if (!Sim.Board.HasGroundItemSeq(seq))
            {
                Sim.InvalidateEatenItemSeq(seq);
                return seq;
            }

            if (fallback < 0)
            {
                fallback = seq;
            }
        }

        if (fallback >= 0)
        {
            Sim.InvalidateEatenItemSeq(fallback);
        }

        return fallback;
    }

    internal void ResetDynamicItemSeq() => _nextDynamicItemSeq = DynamicItemSeqFirst;

    /// <summary>金银岛金钱方块被炸（op 134 → op 295 DynamicItemDrop）。cells 为 (row, col)，与 op 134 线序一致。</summary>
    public void OnLucciTileHit(
        ClientSession client,
        int mapId,
        int itemId,
        int sourceX,
        int sourceY,
        IReadOnlyList<(int Row, int Col)> cells)
    {
        AssertInEventLoop();
        if (IsDestroyed || GameOverSent)
        {
            return;
        }

        if (!IsActiveClient(client))
        {
            return;
        }

        if (itemId is < 1 or > 255)
        {
            return;
        }

        var template = MapCatalog.Of(mapId);
        var targets = cells.Distinct()
            .Where(c => template?.ContainsCell(c.Col, c.Row) != false)
            .Take(255)
            .ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var now = NowMs();
        var drops = targets.Select(cell =>
        {
            var seq = AllocateDynamicItemSeq();
            Sim.Board.AddGroundItem(itemSeq: seq, row: cell.Row, col: cell.Col, itemType: itemId, nowMs: now);
            return new ItemDropEntry(seq, cell.Row, cell.Col);
        }).ToArray();
        Broadcast(new DynamicItemDropPacket(
            ItemId: itemId,
            SourceX: Math.Clamp(sourceX, 0, 0xFFFF),
            SourceY: Math.Clamp(sourceY, 0, 0xFFFF),
            Drops: drops));
    }

    // ========================================================================
    // 怪物模式内部支撑方法（供 MonsterBattleController 调用）
    // ========================================================================

    internal bool IsActiveClient(ClientSession client) =>
        _clientsProvider().Any(c => ReferenceEquals(c, client));

    /// <summary>合并按槽位结算收益并组装 op 150 GameResult（终局结算与怪物模式中间关共用）。</summary>
    internal OutboundPacket BuildGameResultPacket(
        MatchOutcome outcome,
        MatchSettlement? settlement,
        int delayMs,
        bool missionClear = false)
    {
        var mergedSlots = _resultSlotsProvider().Select((snap, idx) =>
        {
            var reward = settlement?.SlotRewards.GetValueOrDefault(idx);
            return snap is GameResultSlotSnapshot.Human human && reward is not null
                ? human with
                {
                    ExpBefore = reward.ExpBefore,
                    ExpAfter = reward.ExpAfter,
                    LucciGained = reward.LucciGained,
                }
                : snap;
        }).ToArray();
        return new GameResultPacket(
            WinnerTeam: outcome.WinnerTeamValue,
            DelayMs: delayMs,
            Slots: mergedSlots,
            MissionClear: missionClear);
    }

    internal MatchSettlement? SettleIntermediateStage() =>
        _onMatchFinished(new MatchOutcome.TeamWin(GameResultPacket.WinnerTeamHuman));

    /// <summary>怪物模式最终关通关胜利（header[0] missionClear = true）。</summary>
    internal void FinishMonsterVictory(int winnerSlot, string detail = "")
    {
        AssertInEventLoop();
        EmitMatchResult(new MatchOutcome.TeamWin(GameResultPacket.WinnerTeamHuman), winnerSlot, MatchEndTrigger.MonsterClear, detail);
    }

    /// <summary>分配一个尚未在活跃炸弹列表中的怪物泡 ID（0x6000..0x7FFF），供瞬爆泡使用。</summary>
    internal int? AllocateMonsterBombId()
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return null;
        }

        for (var i = 0; i < MonsterBombIdLast - MonsterBombIdFirst + 1; i++)
        {
            var candidate = _nextMonsterBombId;
            _nextMonsterBombId = candidate >= MonsterBombIdLast ? MonsterBombIdFirst : candidate + 1;
            if (Sim.FindBombById(candidate) is null)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>同步分配并登记一颗怪物泡（slot = 9，ID 区间 0x6000..0x7FFF）。</summary>
    internal int? RegisterMonsterBomb(
        int row,
        int col,
        bool isMoving = false,
        long? fuseMs = null,
        long landingFuseMs = 2000L)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return null;
        }

        var id = AllocateMonsterBombId();
        if (id is null)
        {
            return null;
        }

        var now = NowMs();
        var fuse = fuseMs ?? Config.Sim.BombFuseMs;
        var registered = Sim.RegisterBomb(
            bombId: id.Value,
            ownerSlotId: BombFlag.MonsterBombSlot,
            row: row,
            col: col,
            power: 1,
            fuseMs: fuse,
            landingFuseMs: landingFuseMs,
            isMoving: isMoving,
            isRemote: false,
            isSpecial: false,
            expireAtOverrideMs: now + Math.Max(fuse, 0L));
        if (registered is null)
        {
            Logger?.LogWarning("[BattleSession] registerMonsterBomb 失败: 仿真内核水泡池已满 (count={Count}) id={Id}", Sim.ActiveBombCount, id);
            return null;
        }

        return id;
    }

    /// <summary>调度受本会话生命周期托管的延时任务；会话 Destroy 时自动取消，防止定时泄漏。</summary>
    internal IDisposable? ScheduleManagedTask(long delayMs, Action task)
    {
        AssertInEventLoop();
        if (IsDestroyed)
        {
            return null;
        }

        IDisposable? scheduled = null;
        scheduled = _game.Executor.Schedule(TimeSpan.FromMilliseconds(Math.Max(delayMs, 0L)), () =>
        {
            if (scheduled is not null)
            {
                _managedFutures.Remove(scheduled);
            }

            if (!IsDestroyed)
            {
                task();
            }
        });
        _managedFutures.Add(scheduled);
        return scheduled;
    }

    /// <summary>怪物模式中间小关通关后暂停仿真循环并清空残留炸弹，保留会话用于无缝换盘（不发 BackToRoom）。</summary>
    internal void PauseForStageTransition()
    {
        AssertInEventLoop();
        _tickFuture?.Dispose();
        _tickFuture = null;
        ClearSimulationState();
    }

    /// <summary>怪物模式客户端换盘加载完毕后重启仿真循环并重置新一关的时限与玩家存活态。</summary>
    internal void ResumeAfterStageTransition(long newMatchTimeoutMs)
    {
        AssertInEventLoop();
        if (CurrentPhase == Phase.Destroyed)
        {
            return;
        }

        _tickFuture?.Dispose();
        Config = Config with { Sim = Config.Sim with { MatchTimeoutMs = newMatchTimeoutMs } };
        Sim.Config = Sim.Config.Copy(matchTimeoutMs: newMatchTimeoutMs);
        foreach (var state in SlotStates)
        {
            state.MatchState = state.HasSeat ? SlotMatchState.Alive : SlotMatchState.OutOfMatch;
            state.IsTrapped = false;
            state.TrappedUntilMs = 0L;
        }

        CurrentPhase = Phase.Running;
        var now = NowMs();
        _matchStartTimeMs = now;
        _lastTickAtMs = now;
        Sim.SyncClock(now, resetElapsed: true);
        _tickFuture = _game.Executor.SchedulePeriodic(
            TimeSpan.FromMilliseconds(BattleConfig.TickIntervalMs), OnTick);
        _game.Executor.Post(OnTick);
    }

    /// <summary>结算后停止对局仿真循环与水泡状态（保留回房定时等待自动回房）。</summary>
    public void StopSimulation()
    {
        AssertInEventLoop();
        _tickFuture?.Dispose();
        _tickFuture = null;
        ClearSimulationState();
    }

    /// <summary>回到房间或强制重置时销毁整场战斗：取消全部定时任务并清空所有战斗状态。</summary>
    public void Destroy()
    {
        AssertInEventLoop();
        if (CurrentPhase == Phase.Destroyed)
        {
            return;
        }

        CurrentPhase = Phase.Destroyed;
        _tickFuture?.Dispose();
        _gameOverFuture?.Dispose();
        _backToRoomFuture?.Dispose();
        _tickFuture = null;
        _gameOverFuture = null;
        _backToRoomFuture = null;
        var managedSnapshot = _managedFutures.ToArray();
        _managedFutures.Clear();
        foreach (var future in managedSnapshot)
        {
            future.Dispose();
        }

        Monster = null;
        BotRunner?.Destroy();
        BotRunner = null;
        ClearSimulationState();
    }

    private void ClearSimulationState()
    {
        Sim.ClearDynamicState();
        Array.Fill(_auditDestroyedBoxCells, false);
        _nextScriptBombId = MapScriptBombPacket.MapScriptBombIdFirst;
        _nextMonsterBombId = MonsterBombIdFirst;
        ResetDynamicItemSeq();
        _movableBoxes.Clear();
        _movableBoxSentAt.Clear();
        _bombMoves.Clear();
        _bombMoveSentAt.Clear();
        _dartDetonations.Clear();
        var dartSnapshot = _dartDetonationFutures.ToArray();
        _dartDetonationFutures.Clear();
        foreach (var future in dartSnapshot)
        {
            future.Dispose();
        }

        var launchSnapshot = _launchedBombActivations.Values.ToArray();
        _launchedBombActivations.Clear();
        foreach (var future in launchSnapshot)
        {
            future.Dispose();
        }
    }

    // ---- IBotBattleHost（BotDriver 解耦接口实现）----
    IReadOnlyList<IBotSlotState> IBotBattleHost.SlotStates => SlotStates;

    IBotSlotState? IBotBattleHost.SlotState(int slotId) => SlotState(slotId);

    long IBotBattleHost.ElapsedAuditMs() => ElapsedAuditMs();

    bool IBotBattleHost.WasBoxDestroyedAt(int row, int col) => WasBoxDestroyedAt(row, col);

    void IBotBattleHost.BroadcastEatItem(int slotId, int row, int col, int itemSeq, int wireType) =>
        Broadcast(new EatItemResultPacket(slotId, row, col, itemSeq, wireType));

    void IBotBattleHost.BroadcastEatObstacle(int slotId, int row, int col) =>
        Broadcast(new EatObstacleResultPacket(slotId, row, col));

    void IBotBattleHost.TrapBomber(int slotId, int posX, int posY) => TrapBomber(slotId, posX, posY);

    void IBotBattleHost.DismountBomber(int slotId, int posX, int posY) => DismountBomber(slotId, posX, posY);

    void IBotBattleHost.FreeBomber(int slotId, int saverSlot, int x, int y) =>
        FreeBomber(slotId, saverSlot: saverSlot, x: x, y: y);

    void IBotBattleHost.SpringJumpBomber(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dirIndex) =>
        SpringJumpBomber(slotId, fromX, fromY, dstRow, dstCol, jumpCount, dirIndex);

    void IBotBattleHost.ActivateShield(int slotId) => ActivateShield(slotId);

    void IBotBattleHost.BreakShield(int slotId) => BreakShield(slotId);

    void IBotBattleHost.OnSimActorDied(int slotId, int killerSlotId) => OnSimActorDied(slotId, killerSlotId);
}
