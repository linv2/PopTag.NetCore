// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/BotDriver.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
// 与 Room/BattleSession 的耦合已改为 IBotBattleHost 接口解耦（见下方接口定义，供 Game 代理实现），
// 本文件不依赖网络/会话类型；debugMode 与日志改为构造注入。
using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Data;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

// 槽位对局状态（对应原版 SlotMatchState，Game 侧适配时映射）。
public enum BotSlotMatchState {
    OutOfMatch,
    Alive,
    Dead,
}

// 在线 Bot 驱动所需的单个槽位只读视图（对应原版 BattleSession.slotStates 元素）。
public interface IBotSlotState {
    int SlotId { get; }
    bool HasSeat { get; }
    BotSlotMatchState MatchState { get; }
    bool IsTrapped { get; }
    int PosX { get; }
    int PosY { get; }
    int GridX { get; }
    int GridY { get; }

    // ServerBot 的大脑 id；非 ServerBot（真人/空位）为 null（对应原版 BattleActor.ServerBot 判定）。
    string? BotBrainId { get; }

    // ServerBot 的 userId（BotBrainId 非 null 时有效）。
    int BotUserId { get; }
}

// 在线 Bot 驱动对对局宿主（原版 BattleSession）的全部依赖面。
// Game 代理在 BattleSession 上实现本接口：广播方法负责组包与发送，
// TrapBomber/FreeBomber 等负责协议同步（sim 内部状态已由 BattleSimulation 维护）。
public interface IBotBattleHost {
    int BoardHeight { get; }
    int BoardWidth { get; }
    BattleSimulation Sim { get; }
    IReadOnlyList<IBotSlotState> SlotStates { get; }
    bool IsDestroyed { get; }
    bool GameOverSent { get; }

    IBotSlotState? SlotState(int slotId);
    long ElapsedAuditMs();
    bool WasBoxDestroyedAt(int row, int col);

    void BroadcastBotBombPlaced(int slotId, int bombId, int row, int col, int power);
    void BroadcastBotBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol);

    // 对应原版 broadcast(EatItemResult(slotId, row, col, itemSeq, wireType))，wireType 已钳制 0..255。
    void BroadcastEatItem(int slotId, int row, int col, int itemSeq, int wireType);

    // 对应原版 broadcast(EatObstacleResult(slotId, row, col))。
    void BroadcastEatObstacle(int slotId, int row, int col);

    void TrapBomber(int slotId, int posX, int posY);
    void DismountBomber(int slotId, int posX, int posY);
    void FreeBomber(int slotId, int saverSlot = -1, int x = -1, int y = -1);
    void SpringJumpBomber(int slotId, int fromX, int fromY, int dstRow, int dstCol, int jumpCount, int dirIndex);
    void ActivateShield(int slotId);
    void BreakShield(int slotId);
    void BroadcastBotDartThrown(int slotId, int startX, int startY, int dirIndex, int rangePx);
    void OnSimActorDied(int slotId, int killerSlotId);
}

// 在线服务端 PvP Bot 的轻量级网络协议适配壳（薄 Adapter）：
// - 所有物理移动、40×40 碰撞与拐角滑动、水柱受困、救援/补刀、道具拾取与放泡规则已统一收口至纯仿真内核 BattleSimulation；
// - 本类仅保留在线客户端特有的协议职责：
//   1. 开局出场动画锁（等待客户端 C→S op 172 或兜底超时，避免抢跑覆盖 action=24）；
//   2. UDP Peer 周期保活探测（sendProbe）与 udpSeq 递增发送（sendMove）；
//   3. 将 BattleEventSink 事件翻译为宿主的 TCP 协议广播与 UDP 帧。
//
// 高速无头模拟（进化评测 / RL）请直接使用 BattleSimulation / HeadlessMatchRunner /
// BattleGymEnv，完全脱离本类与网络层。
public sealed class BotBattleRunner {
    private sealed class OnlineBotBinding {
        public OnlineBotBinding(int slotId, int userId, BotBrain brain) {
            SlotId = slotId;
            UserId = userId;
            Brain = brain;
        }

        public int SlotId { get; }
        public int UserId { get; }
        public BotBrain Brain { get; }
        public int UdpSeq { get; set; } = 1;
        public long LastProbeAtMs { get; set; }
        public int LastGridRow { get; set; } = int.MinValue;
        public int LastGridCol { get; set; } = int.MinValue;
        public int LastAuditPosX { get; set; } = int.MinValue;
        public int LastAuditPosY { get; set; } = int.MinValue;
    }

    // BattleEventSink 适配：把 sim 事件翻译为宿主广播（对应原版匿名 object : BattleEventSink）。
    private sealed class OnlineEventSink : BattleEventSink {
        private readonly BotBattleRunner _outer;

        public OnlineEventSink(BotBattleRunner outer) {
            _outer = outer;
        }

        public void OnActorMoved(int slotId, int posX, int posY, int action) {
            if (!_outer._bots.TryGetValue(slotId, out var bot)) {
                return;
            }
            var seq = bot.UdpSeq;
            bot.UdpSeq = (bot.UdpSeq + 1) & 0xFF;
            _outer._sendMove(slotId, bot.UserId, posX, posY, action, seq);
            if (_outer._debugMode) {
                _outer.AuditBotMove(bot, posX, posY, action, seq);
            }
        }

        public void OnBombPlaced(int slotId, int bombId, int row, int col, int power) {
            _outer._battle.BroadcastBotBombPlaced(slotId, bombId, row, col, power);
        }

        public void OnBoxPushed(int slotId, int boxSeq, int fromRow, int fromCol, int toRow, int toCol) {
            _outer._battle.BroadcastBotBoxPushed(slotId, boxSeq, fromRow, fromCol, toRow, toCol);
        }

        public void OnItemPicked(int slotId, int row, int col, int itemSeq, int itemType) {
            var wireType = Math.Clamp(itemType, 0, 255);
            _outer._battle.BroadcastEatItem(slotId, row, col, itemSeq, wireType);
            if (_outer._debugMode) {
                _outer._logDebug?.Invoke(
                    $"[BattleAudit][op143] +{_outer._battle.ElapsedAuditMs()}ms Bot拾取道具: " +
                    $"slot={slotId} grid=({row},{col}) seq={itemSeq} type={wireType}");
            }
        }

        public void OnObstacleConsumed(int slotId, int row, int col) {
            _outer._battle.BroadcastEatObstacle(slotId, row, col);
            if (_outer._debugMode) {
                _outer._logDebug?.Invoke(
                    $"[BattleAudit][op144] +{_outer._battle.ElapsedAuditMs()}ms Bot触发障碍: " +
                    $"slot={slotId} grid=({row},{col})");
            }
        }

        public void OnActorTrapped(int slotId, int posX, int posY, int attackerSlotId) {
            _outer._battle.TrapBomber(slotId, posX, posY);
        }

        public void OnActorDismounted(int slotId, int posX, int posY) {
            _outer._battle.DismountBomber(slotId, posX, posY);
        }

        public void OnActorRescued(int slotId, int saverSlotId, int posX, int posY) {
            _outer._battle.FreeBomber(slotId, saverSlot: saverSlotId, x: posX, y: posY);
        }

        public void OnActorUsedNeedle(int slotId, int posX, int posY) {
            _outer._battle.FreeBomber(slotId);
        }

        public void OnActorSpringJumped(
            int slotId,
            int fromX,
            int fromY,
            int dstRow,
            int dstCol,
            int jumpCount,
            int dirIndex) {
            if (_outer._bots.TryGetValue(slotId, out var bot)) {
                bot.LastAuditPosX = int.MinValue;
                bot.LastAuditPosY = int.MinValue;
            }
            _outer._battle.SpringJumpBomber(slotId, fromX, fromY, dstRow, dstCol, jumpCount, dirIndex);
        }

        public void OnActorShieldActivated(int slotId, long durationMs) {
            _outer._battle.ActivateShield(slotId);
        }

        public void OnActorShieldBroken(int slotId, long remainingMs) {
            _outer._battle.BreakShield(slotId);
        }

        public void OnActorThrewDart(
            int slotId,
            int startX,
            int startY,
            int dirIndex,
            int rangePx,
            int targetBombId,
            int delayMs) {
            _outer._battle.BroadcastBotDartThrown(slotId, startX, startY, dirIndex, rangePx);
        }

        public void OnActorDied(int slotId, int killerSlotId) {
            // sim.KillActor 已完成存活校验与状态置死，直接走协议广播与胜负结算，避免回调重入命中存活守卫
            _outer._battle.OnSimActorDied(slotId, killerSlotId);
        }
    }

    // 开局锁定兜底超时（毫秒）：正常对局由客户端 C→S op 172 (BomberActionAckReq) 精确解锁。
    public const long DefaultIntroFallbackTimeoutMs = 5_000L;

    // 被困超时自动阵亡时长（毫秒），与 SimConfig.DefaultTrappedTimeoutMs 同源。
    public const long TrappedTimeoutMs = SimConfig.DefaultTrappedTimeoutMs;

    private const long UdpKeepaliveIntervalMs = 800L;

    private readonly IBotBattleHost _battle;
    private readonly int _mapId;
    private readonly IReadOnlyDictionary<int, (int, int)> _spawnPixels;
    private readonly Action<int> _sendProbe;
    private readonly Action<int, int, int, int, int, int> _sendMove;
    private readonly Func<string, BotBrain> _brainFactory;
    private readonly long _introFallbackTimeoutMs;
    private readonly bool _debugMode;
    private readonly Action<string>? _logInfo;
    private readonly Action<string>? _logWarn;
    private readonly Action<string>? _logDebug;

    // 保序字典（原版 linkedMapOf）：仅 clear/增，迭代顺序即挂载顺序。
    private readonly Dictionary<int, OnlineBotBinding> _bots = new();
    private readonly OnlineEventSink _onlineEventSink;
    private long _startedAtMs;
    private long _activeStartedAtMs = -1L;

    public BotBattleRunner(
        IBotBattleHost battle,
        int mapId,
        IReadOnlyDictionary<int, (int, int)> spawnPixels,
        Action<int> sendProbe,
        Action<int, int, int, int, int, int> sendMove,
        Func<string, BotBrain>? brainFactory = null,
        long introFallbackTimeoutMs = DefaultIntroFallbackTimeoutMs,
        bool debugMode = false,
        Action<string>? logInfo = null,
        Action<string>? logWarn = null,
        Action<string>? logDebug = null) {
        _battle = battle;
        _mapId = mapId;
        _spawnPixels = spawnPixels;
        _sendProbe = sendProbe;
        _sendMove = sendMove;
        _brainFactory = brainFactory ?? BotBrainRegistry.Create;
        _introFallbackTimeoutMs = introFallbackTimeoutMs;
        _debugMode = debugMode;
        _logInfo = logInfo;
        _logWarn = logWarn;
        _logDebug = logDebug;
        _onlineEventSink = new OnlineEventSink(this);
    }

    public bool IsIntroUnlocked { get; private set; }

    public bool HasBots => _bots.Count > 0;

    public void Init(long nowMs) {
        _startedAtMs = nowMs;
        _activeStartedAtMs = -1L;
        IsIntroUnlocked = false;
        _bots.Clear();
        var rows = _battle.BoardHeight;
        var cols = _battle.BoardWidth;
        var sim = _battle.Sim;
        sim.SyncClock(nowMs, resetElapsed: true);

        // 若调用方通过 spawnPixels 显式覆盖出生坐标（如真实开局或单测自定义点位），直接写入 sim 唯一槽位存储
        foreach (var state in _battle.SlotStates) {
            if (!_spawnPixels.TryGetValue(state.SlotId, out var spawn)) {
                continue;
            }
            if (state.HasSeat) {
                var simSlot = sim.Slot(state.SlotId);
                if (simSlot is not null) {
                    simSlot.PosX = spawn.Item1;
                    simSlot.PosY = spawn.Item2;
                    simSlot.GridRow = SimConfig.PixelToGridRow(spawn.Item2, rows);
                    simSlot.GridCol = SimConfig.PixelToGridCol(spawn.Item1, cols);
                }
            }
        }

        foreach (var state in _battle.SlotStates) {
            if (state.BotBrainId is null) {
                continue;
            }
            var brain = _brainFactory(state.BotBrainId);
            brain.Reset();
            var simSlot = sim.Slot(state.SlotId);
            if (simSlot is not null) {
                if (!_spawnPixels.ContainsKey(state.SlotId) && simSlot.PosX == 0 && simSlot.PosY == 0) {
                    var (startX, startY) = SimConfig.DefaultSpawnPixel(state.SlotId);
                    simSlot.PosX = startX;
                    simSlot.PosY = startY;
                    simSlot.GridRow = SimConfig.PixelToGridRow(startY, rows);
                    simSlot.GridCol = SimConfig.PixelToGridCol(startX, cols);
                }
                simSlot.LastMoveDir = BotMoveDirection.Down;
                simSlot.MoveRemainderSubPx = 0L;
                simSlot.LastBombAtMs = nowMs - sim.Config.MinBombCooldownMs;
            }

            _bots[state.SlotId] = new OnlineBotBinding(state.SlotId, state.BotUserId, brain);
        }
        if (_bots.Count > 0) {
            _logInfo?.Invoke(
                $"[BotRunner] 已挂载 {_bots.Count} 个服务端 Bot (board={cols}x{rows}): " +
                string.Join(", ", _bots.Values.Select(bot => {
                    var s = _battle.SlotState(bot.SlotId);
                    return $"slot={bot.SlotId}(brain={bot.Brain.Id},pos=({s?.PosX},{s?.PosY}),cell=({s?.GridX},{s?.GridY}))";
                })));
        }
    }

    // 解除开局出场动画 (CA.exe action=24) 锁定，允许服务端 Bot 开始决策、发 UDP Move 与放泡。
    // 幂等：多次触发（例如客户端同帧为多名角色连续上报 op 172）仅首次生效。
    public bool UnlockIntro(string reason) {
        if (IsIntroUnlocked) {
            return false;
        }
        IsIntroUnlocked = true;
        _logInfo?.Invoke($"[BotRunner] 解锁 Bot 开局行动 (reason={reason})");
        return true;
    }

    // 收到真人 UDP 探测包时，为全部活跃 Bot 回发 Peer 保活包，立即建立双向通道。
    public void RespondProbes(long nowMs) {
        foreach (var bot in _bots.Values) {
            bot.LastProbeAtMs = nowMs;
            _sendProbe(bot.SlotId);
        }
    }

    // 每帧（默认 33ms）推进在线 Bot：维护 UDP 保活并委托宿主 sim 执行零分配物理与交互。
    public void Tick(long nowMs, long dtMs) {
        if (_bots.Count == 0) {
            return;
        }

        if (!IsIntroUnlocked) {
            // 开局出场动画期 (CA.exe action=24)：仅维持 UDP Probe 保活，
            // 绝不发 UDP Move / 不放泡，避免 sub_4618B1 覆盖客户端 action=24 导致 Bot 抢跑。
            foreach (var bot in _bots.Values) {
                var state = _battle.SlotState(bot.SlotId);
                if (state is null) {
                    continue;
                }
                if (state.MatchState != BotSlotMatchState.Alive) {
                    continue;
                }
                if (nowMs - bot.LastProbeAtMs >= UdpKeepaliveIntervalMs) {
                    bot.LastProbeAtMs = nowMs;
                    _sendProbe(bot.SlotId);
                }
            }
            if (_introFallbackTimeoutMs >= 0L && nowMs - _startedAtMs >= _introFallbackTimeoutMs) {
                UnlockIntro($"fallback_timeout_{_introFallbackTimeoutMs}ms");
            } else {
                return;
            }
        }

        if (_activeStartedAtMs < 0L) {
            _activeStartedAtMs = nowMs;
        }
        var elapsedMs = Math.Max(nowMs - _activeStartedAtMs, 0L);
        var clampedDt = Math.Clamp(dtMs, 1L, 200L);
        var sim = _battle.Sim;

        sim.SyncClock(nowMs);
        sim.SetElapsedMs(elapsedMs);

        // 1) 受困态救援 / 补刀 / 超时死亡 + 水柱命中判定（统一走 BattleSimulation）
        sim.StepTrappedAndFlamePhase(_onlineEventSink);
        if (_battle.IsDestroyed || _battle.GameOverSent) {
            return;
        }

        // 2) 为全部存活未受困 Bot 执行决策与单步物理/交互
        foreach (var bot in _bots.Values) {
            if (_battle.IsDestroyed || _battle.GameOverSent) {
                break;
            }
            var state = _battle.SlotState(bot.SlotId);
            if (state is null) {
                continue;
            }
            if (state.MatchState != BotSlotMatchState.Alive) {
                continue;
            }

            if (nowMs - bot.LastProbeAtMs >= UdpKeepaliveIntervalMs) {
                bot.LastProbeAtMs = nowMs;
                _sendProbe(bot.SlotId);
            }

            if (sim.IsRideAnimLocked(bot.SlotId) || sim.IsSpringJumping(bot.SlotId)) {
                continue;
            }
            if (state.IsTrapped && sim.Slot(bot.SlotId)?.Stats?.ActiveItemKind != ActiveItemKind.Needle) {
                continue;
            }

            var view = sim.ObservationView(bot.SlotId);
            BotBattleIntent intent;
            try {
                intent = bot.Brain.DecideBattle(view);
            } catch (Exception e) {
                _logWarn?.Invoke($"[BotRunner] slot={bot.SlotId} brain='{bot.Brain.Id}' 决策异常: {e.Message}");
                intent = new BotBattleIntent();
            }

            sim.SetIntent(bot.SlotId, intent);
            sim.StepSingleActorIntent(bot.SlotId, clampedDt, _onlineEventSink);
        }
    }

    private void AuditBotMove(OnlineBotBinding bot, int posX, int posY, int action, int seq) {
        var row = SimConfig.PixelToGridRow(posY, _battle.BoardHeight);
        var col = SimConfig.PixelToGridCol(posX, _battle.BoardWidth);
        if (bot.LastAuditPosX != int.MinValue) {
            var jumpDist = Math.Abs(posX - bot.LastAuditPosX) + Math.Abs(posY - bot.LastAuditPosY);
            if (jumpDist >= SimConfig.CellPx) {
                _logWarn?.Invoke(
                    $"[BattleAudit][BotAnomaly] +{_battle.ElapsedAuditMs()}ms slot={bot.SlotId} " +
                    $"单步坐标跳变: ({bot.LastAuditPosX},{bot.LastAuditPosY})->({posX},{posY}) " +
                    $"jump={jumpDist}px action={action} udpSeq={seq}");
            }
        }
        if (row != bot.LastGridRow || col != bot.LastGridCol) {
            if (_battle.WasBoxDestroyedAt(row, col)) {
                _logDebug?.Invoke(
                    $"[BattleAudit][BotMove] +{_battle.ElapsedAuditMs()}ms slot={bot.SlotId} " +
                    $"进入已毁方块格: ({bot.LastGridRow},{bot.LastGridCol})->({row},{col}) " +
                    $"pos=({posX},{posY}) action={action} udpSeq={seq}");
            }
            var sim = _battle.Sim;
            var canPassBox = sim.Slot(bot.SlotId)?.Stats?.CanPassBox ?? false;
            var cellOk = sim.Board.IsWalkable(row, col) || (canPassBox && sim.Board.IsDestructible(row, col));
            if (!cellOk) {
                _logWarn?.Invoke(
                    $"[BattleAudit][BotAnomaly] +{_battle.ElapsedAuditMs()}ms slot={bot.SlotId} " +
                    $"踏入不可通行格: ({row},{col}) pos=({posX},{posY}) canPassBox={canPassBox} action={action}");
            }
        }
        bot.LastGridRow = row;
        bot.LastGridCol = col;
        bot.LastAuditPosX = posX;
        bot.LastAuditPosY = posY;
    }

    public void Destroy() {
        IsIntroUnlocked = false;
        _activeStartedAtMs = -1L;
        _bots.Clear();
    }
}
