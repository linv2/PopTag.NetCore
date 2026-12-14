// 移植自 BnbEmu main/kotlin/bnbemu/server/LobbyPeriodicPush.kt（基线 e5f5491），逐函数对照。
// liveLobbyRoster/liveSessionEntries 的生成逻辑自 packet/lobby 同步移植于此（依赖在线会话集合，属大厅状态）。
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.User;

namespace BnbEmu.Server.Game;

/// <summary>
/// 大厅期周期推送（S→C op 81 / 72 / 122 / 87 / 86）。
/// 背景（见 docs/agents-notes-lobby.md 与 AGENTS.md 步骤 7）：真实服务器在进频道握手之后的大厅期
/// 会周期重发这 5 个包，客户端靠它们刷新名册、频道在线用户、Lucci、房间列表。
/// 推送间隔 30 秒是保守选择（现有资料无可量化间隔证据，不要说成真实服务器间隔）：
/// 名册/房间列表靠进出事件即时更新已覆盖“立刻可见”，周期推送只是兜底刷新。
/// 实现：全局单一定时任务跑在 GameExecutor 游戏线程上（与全部协议处理同一线程），
/// 每轮遍历大厅期连线；只发给已绑定玩家且 stage == Lobby(11) 的连接，
/// 进房/对局/商城连接自动排除，登录连线因未绑定 playerId 也被排除。
/// op 86 周期包是空增量（两段计数均为 0）：真实房间增删改由 LobbyRooms 在事件发生时立即下发。
/// </summary>
public sealed class LobbyPeriodicPush
{
    /// <summary>大厅期周期推送间隔（秒）：30 秒为保守假设，非实测值。</summary>
    public const long IntervalSeconds = 30L;

    /// <summary>客户端名册槽位数组上限（抓包样本为 8，超出截断）。</summary>
    private const int RosterCapacity = 8;

    private readonly GameContext _game;
    private readonly object _lock = new();
    private IDisposable? _scheduled;

    public LobbyPeriodicPush(GameContext game) => _game = game;

    /// <summary>
    /// 启动全局周期推送任务（幂等：已在运行则直接返回）。
    /// <paramref name="intervalSeconds"/> 仅供单元测试注入短间隔；线上默认 30 秒，跑在 GameExecutor 上。
    /// </summary>
    public void Start(long intervalSeconds = IntervalSeconds)
    {
        lock (_lock)
        {
            if (_scheduled is not null)
            {
                return;
            }

            _scheduled = _game.Executor.SchedulePeriodic(
                TimeSpan.FromSeconds(intervalSeconds),
                () =>
                {
                    try
                    {
                        PushOnce();
                    }
                    catch (Exception ex)
                    {
                        _game.Logger?.LogError("[LobbyPush] 周期推送失败: {Message}", ex.Message);
                    }
                });
        }

        _game.Logger?.LogInformation(
            "[LobbyPush] 大厅周期推送已启动，间隔 {Interval}s (op 81/72/122/87/86)", intervalSeconds);
    }

    /// <summary>停止周期推送任务（幂等）；已排程但未执行的轮次不会再跑。</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _scheduled?.Dispose();
            _scheduled = null;
        }
    }

    /// <summary>周期推送任务是否在运行（供诊断/测试）。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _scheduled is not null;
            }
        }
    }

    /// <summary>
    /// 对当前全部大厅期连线推一轮 5 个包。
    /// 全局量（op 72 用户列表、op 87 房间列表、op 86 空增量）每轮只生成一次；
    /// 逐连接量（op 81 名册含本人、op 122 本机 Lucci）按各连接玩家生成。
    /// 单个连接发送失败不影响其他连接（逐连接捕获并记 warn）。
    /// </summary>
    public void PushOnce()
    {
        var clients = _game.LobbyClients();
        if (clients.Count == 0)
        {
            return;
        }

        var sessionList = new SessionListPacket(LiveSessionEntries());
        var roomList = _game.LobbyRooms.RoomList();
        var noChange = new RoomListUpdatePacket();
        foreach (var client in clients)
        {
            var player = _game.Players.CurrentPlayer(client);
            if (player is null)
            {
                continue;
            }

            try
            {
                client.Send(
                    new JoinSessionResultPacket(LiveLobbyRoster(player.CharName, player.UserId)),
                    sessionList,
                    new UserDynamicInfoValuePacket(0, player.Lucci),
                    roomList,
                    noChange);
            }
            catch (Exception ex)
            {
                _game.Logger?.LogWarning("[LobbyPush] 向 {CharName} 推送失败: {Message}", player.CharName, ex.Message);
            }
        }
    }

    /// <summary>
    /// 按当前真实大厅在线玩家生成 op 81 名册（原 packet/lobby/JoinSessionResult.kt 的 liveLobbyRoster）。
    /// 请求者本人一定在内（不在大厅列表里时补上）；客户端名册槽位数组按样本为 8，超出的截断。
    /// 注：原版名册为空时回落抓包样本名册，但本人补入后恒非空，该分支不可达，此处不复制样本数据。
    /// </summary>
    public IReadOnlyList<RosterEntry> LiveLobbyRoster(string selfName, int selfUserId)
    {
        var live = new List<RosterEntry>();
        foreach (var client in _game.LobbyClients())
        {
            if (_game.Players.CurrentPlayer(client) is { } profile)
            {
                live.Add(new RosterEntry(profile.CharName, profile.UserId));
            }
        }

        if (live.All(e => e.AccountId != selfUserId))
        {
            live.Add(new RosterEntry(selfName, selfUserId));
        }

        return live.Take(RosterCapacity).ToArray();
    }

    /// <summary>
    /// 按当前真实在线玩家生成 op 72 条目（原 packet/lobby/SessionList.kt 的 liveSessionEntries）。
    /// 注：原版无在线玩家时回落抓包样本条目（保持回放逐字节行为）；周期推送只在有大厅玩家时调用，
    /// 该回落由握手推送路径的包层默认参数负责，此处只产真实条目。
    /// </summary>
    public IReadOnlyList<SessionEntry> LiveSessionEntries()
    {
        var live = new List<SessionEntry>();
        foreach (var client in _game.ConnectedClients())
        {
            if (_game.Players.CurrentPlayer(client) is { } profile)
            {
                live.Add(new SessionEntry(profile.CharName, profile.Level));
            }
        }

        return live;
    }
}
