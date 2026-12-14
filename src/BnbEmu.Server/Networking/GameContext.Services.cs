using Microsoft.Extensions.Logging;
using BnbEmu.Server.Game;
using BnbEmu.Server.Services;

namespace BnbEmu.Server.Networking;

/// <summary>
/// GameContext 的服务与大厅状态 partial（Game 模块维护）：
/// 玩家/市场服务、局内 UDP 桥、大厅房间发布中心与周期推送、房间索引便捷入口。
/// Players/Market/BattleUdp 由 Program 装配时赋值（见 <see cref="WireGameServices"/>）；
/// LobbyRooms/LobbyPush 首次访问时按本上下文惰性创建，保证同一进程只有一份大厅状态。
/// </summary>
public sealed partial class GameContext
{
    private LobbyRooms? _lobbyRooms;
    private LobbyPeriodicPush? _lobbyPush;

    /// <summary>玩家档案服务（原 object PlayerService）；装配前访问会得到 null 引用，业务入口须先装配。</summary>
    public PlayerService Players { get; set; } = null!;

    /// <summary>玩家市场服务（原 object MarketService 的实例化对应物）。</summary>
    public MarketService Market { get; set; } = null!;

    /// <summary>局内 UDP 中继桥；未装配（纯逻辑测试）时为 null，Bot 探测/移动发送自动跳过。</summary>
    public BattleUdpBridge? BattleUdp { get; set; }

    /// <summary>业务日志（Program 装配时注入；未注入时 Game 模块静默，不影响逻辑）。</summary>
    public ILogger? Logger { get; set; }

    /// <summary>大厅房间列表发布中心（原 object LobbyRooms，状态收敛到本上下文）。</summary>
    public LobbyRooms LobbyRooms => _lobbyRooms ??= new LobbyRooms(this);

    /// <summary>大厅周期推送（原 object LobbyPeriodicPush，定时器归 GameExecutor）。</summary>
    public LobbyPeriodicPush LobbyPush => _lobbyPush ??= new LobbyPeriodicPush(this);

    /// <summary>最近进入/创建的房间（兼容原 Room.current 的测试与调试入口；业务路由请用 RoomById/RoomOf）。</summary>
    public Room? CurrentRoom { get; internal set; }

    /// <summary>当前存在的所有房间实例（多房间共存；大厅快照见 <see cref="LobbyRooms"/>）。</summary>
    public IReadOnlyList<Room> AllRooms() => Rooms.OfType<Room>().ToArray();

    /// <summary>按房间号定位房间（原 Room.byId）。</summary>
    public Room? RoomById(int roomId) => FindRoom(roomId) as Room;

    /// <summary>
    /// 装配业务服务并接线断线离房回调（Program 启动时调用一次）：
    /// 断线清理在游戏线程执行（TcpGameServer 已投递到 Executor），与原
    /// ClientSocket.channelInactive → Room.leaveIfMember 语义一致。
    /// </summary>
    public void WireGameServices(PlayerService players, MarketService market, BattleUdpBridge? battleUdp = null, ILogger? logger = null)
    {
        Players = players;
        Market = market;
        BattleUdp = battleUdp;
        Logger = logger;
        OnSessionDisconnected = session => Room.LeaveIfMember(this, session);
    }
}
