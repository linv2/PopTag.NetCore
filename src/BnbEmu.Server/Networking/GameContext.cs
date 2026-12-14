using System.Collections.Concurrent;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Networking;

/// <summary>
/// 全局游戏状态收敛点（替代原版 object/companion 全局可变状态），单例注入。
/// 本文件为骨架部分：配置、执行器、会话集合、房间集合占位、断线回调；
/// PlayerService/MarketService 等服务属性由 Services/Game 模块以 partial 追加
/// （例如 public required PlayerService Players { get; init; }），避免骨架层反向依赖未落地模块。
/// 业务状态只应在 <see cref="Executor"/> 游戏线程上读写。
/// </summary>
public sealed partial class GameContext
{
    private readonly ConcurrentDictionary<ClientSession, byte> _sessions = new();
    private readonly ConcurrentDictionary<int, IRoom> _rooms = new();

    public GameContext(AppConfig config, GameExecutor executor, PacketRegistry registry)
    {
        Config = config;
        Executor = executor;
        Registry = registry;
    }

    public AppConfig Config { get; }

    /// <summary>单线程串行执行器（原单 EventLoop 语义）：Post 投递、Schedule/SchedulePeriodic 定时调度可取消。</summary>
    public GameExecutor Executor { get; }

    /// <summary>opcode 注册表（handler 与出站实体绑定）。</summary>
    public PacketRegistry Registry { get; }

    /// <summary>断线清理回调（原 Room.leaveIfMember 等），由 Game 模块在启动时赋值；在游戏线程上调用。</summary>
    public Action<ClientSession>? OnSessionDisconnected { get; set; }

    /// <summary>全部在线会话快照。</summary>
    public IReadOnlyCollection<ClientSession> Sessions => _sessions.Keys.ToArray();

    /// <summary>当前处于大厅舞台且已绑定玩家档案的活跃连线（供大厅聊天广播）。</summary>
    public IReadOnlyList<ClientSession> LobbyClients() =>
        _sessions.Keys
            .Where(s => s.IsConnected && s.PlayerId is not null && s.Stage == ServerConstants.LobbyStageId)
            .ToArray();

    /// <summary>所有已绑定玩家档案的活跃连线（供频道用户列表/名册取真实在线玩家）。</summary>
    public IReadOnlyList<ClientSession> ConnectedClients() =>
        _sessions.Keys.Where(s => s.IsConnected && s.PlayerId is not null).ToArray();

    /// <summary>全部房间快照（UDP 中继定位房间用）。</summary>
    public IReadOnlyCollection<IRoom> Rooms => _rooms.Values.ToArray();

    public void RegisterSession(ClientSession session) => _sessions[session] = 0;

    public void UnregisterSession(ClientSession session) => _sessions.TryRemove(session, out _);

    /// <summary>登记房间（Game 模块建房时调用）；同号覆盖。</summary>
    public void RegisterRoom(IRoom room) => _rooms[room.RoomId] = room;

    public void UnregisterRoom(int roomId) => _rooms.TryRemove(roomId, out _);

    public IRoom? FindRoom(int roomId) => _rooms.TryGetValue(roomId, out var room) ? room : null;

    /// <summary>按会话定位其房间（优先会话上维护的引用，回落遍历房间成员）。</summary>
    public IRoom? RoomOf(ClientSession session) =>
        session.Room ?? _rooms.Values.FirstOrDefault(r => r.Clients.Contains(session));
}
