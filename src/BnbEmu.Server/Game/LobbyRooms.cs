// 移植自 BnbEmu main/kotlin/bnbemu/server/LobbyRooms.kt（基线 e5f5491），逐函数对照。
// 全局 object 状态收敛到 GameContext.LobbyRooms 实例；条目差分复用包层 RoomListUpdateEntry.Diff。
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

/// <summary>
/// 大厅房间列表的全局发布中心。
/// Room 状态只在游戏线程读写；这里只保存不可变的 <see cref="RoomEntry"/> 快照。
/// 房间通过 <see cref="Publish"/>/<see cref="Update"/>/<see cref="Remove"/> 推入快照，
/// 本类负责向当前处于大厅舞台的连线广播 S→C op 86。
/// 房间号按连接独立分配，增删事件按真实协议的 op 86 增量格式下发。
/// </summary>
public sealed class LobbyRooms
{
    private readonly GameContext _game;
    private readonly object _lock = new();
    private readonly Dictionary<int, RoomEntry> _rooms = new();
    private int _nextSessionId = Room.DefaultSessionId;

    public LobbyRooms(GameContext game) => _game = game;

    /// <summary>分配一个当前未被占用的 u16 房号；从抓包默认值 75 开始，0 保留。</summary>
    public int AllocateSessionId()
    {
        lock (_lock)
        {
            var candidate = _nextSessionId;
            for (var i = 0; i < 0xFFFF; i++)
            {
                if (candidate is < 1 or > 0xFFFF)
                {
                    candidate = 1;
                }

                if (!_rooms.ContainsKey(candidate))
                {
                    _nextSessionId = candidate >= 0xFFFF ? 1 : candidate + 1;
                    return candidate;
                }

                candidate = candidate >= 0xFFFF ? 1 : candidate + 1;
            }
        }

        throw new InvalidOperationException("没有可用的房间号");
    }

    /// <summary>返回当前大厅房间列表快照（按建房顺序）。</summary>
    public IReadOnlyList<RoomEntry> Entries()
    {
        lock (_lock)
        {
            return _rooms.Values.ToArray();
        }
    }

    public bool Contains(int roomId)
    {
        lock (_lock)
        {
            return _rooms.ContainsKey(roomId);
        }
    }

    /// <summary>新房间发布：先进入大厅快照，再通知其他大厅玩家「新增一间房」。</summary>
    public void Publish(Room room, RoomEntry entry, ClientSession? creator = null)
    {
        IReadOnlyList<ClientSession> targets;
        lock (_lock)
        {
            _rooms[entry.RoomId] = entry;
            targets = LobbyTargets(creator);
        }

        _game.Logger?.LogInformation(
            "[LobbyRooms] 发布房间 id={RoomId} handle={Handle} name='{Name}' type={Type} map={Map} players={Cur}/{Max} -> {Targets} 位大厅玩家",
            entry.RoomId, entry.Handle, entry.Name, entry.SessionType, entry.MapId,
            entry.CurPlusClosed, entry.MaxPlusClosed, targets.Count);
        Broadcast(targets, new RoomListUpdatePacket(Adds: [entry]));
    }

    /// <summary>房间状态变化：按字段差异发送 op 86 update；未发布过的房间自动忽略。</summary>
    public void Update(Room room, RoomEntry entry)
    {
        IReadOnlyList<ClientSession> targets;
        RoomListUpdatePacket packet;
        lock (_lock)
        {
            if (!_rooms.TryGetValue(entry.RoomId, out var old) || old == entry)
            {
                return;
            }

            _rooms[entry.RoomId] = entry;
            var diff = RoomListUpdateEntry.Diff(old, entry);
            if (diff is null)
            {
                return;
            }

            targets = LobbyTargets();
            packet = new RoomListUpdatePacket(Updates: [diff]);
        }

        _game.Logger?.LogDebug("[LobbyRooms] 更新房间 id={RoomId} name='{Name}'", entry.RoomId, entry.Name);
        Broadcast(targets, packet);
    }

    /// <summary>房间销毁/玩家离开房间：通知大厅移除该条目。</summary>
    public void Remove(Room room)
    {
        IReadOnlyList<ClientSession> targets;
        RoomListUpdatePacket packet;
        lock (_lock)
        {
            if (!_rooms.Remove(room.SessionId, out var old))
            {
                return;
            }

            targets = LobbyTargets();
            packet = new RoomListUpdatePacket(Removes: [new RoomListRemove(old.RoomId, old.Handle)]);
        }

        _game.Logger?.LogInformation(
            "[LobbyRooms] 移除房间 id={RoomId} -> {Targets} 位大厅玩家", room.SessionId, targets.Count);
        Broadcast(targets, packet);
    }

    /// <summary>仅供单元测试/进程清理使用。</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _rooms.Clear();
            _nextSessionId = Room.DefaultSessionId;
        }
    }

    /// <summary>大厅期房间列表全量快照；大厅握手与回到大厅时使用。</summary>
    public OutboundPacket RoomList() => new RoomListPacket(Entries());

    private IReadOnlyList<ClientSession> LobbyTargets(ClientSession? exclude = null) =>
        _game.LobbyClients().Where(c => !ReferenceEquals(c, exclude)).ToArray();

    private static void Broadcast(IReadOnlyList<ClientSession> targets, OutboundPacket packet)
    {
        foreach (var client in targets)
        {
            if (client.IsConnected)
            {
                client.Send(packet);
            }
        }
    }

}

/// <summary>房间到大厅条目的折叠与同步扩展。</summary>
public static class RoomLobbyExtensions
{
    /// <summary>
    /// 把房间当前状态折叠成 op 87/86 使用的列表条目。
    /// <paramref name="fallbackUserId"/> 用于没有绑定玩家连线的测试/兜底路径；正常建房以 Room.OwnerUserId 为准。
    /// </summary>
    public static RoomEntry ToRoomEntry(this Room room, int fallbackUserId = 0)
    {
        var closedSlots = room.Slots.Count(s => (s.State & Packets.Room.SlotFlag.Closed) != 0);
        var protocolHumanCount = Math.Max(room.Slots.Count(s => s.IsProtocolHuman), 1);
        var handle = room.OwnerUserId != 0
            ? room.OwnerUserId
            : room.Slots.FirstOrDefault(s => (s.State & Packets.Room.SlotFlag.Chief) != 0 && s.HumanUserId is not null)?.HumanUserId
              ?? room.Slots.FirstOrDefault(s => s.HumanUserId is not null)?.HumanUserId
              ?? fallbackUserId;
        return new RoomEntry(
            RoomId: room.SessionId,
            Handle: handle,
            Name: room.Name,
            HasPassword: room.Password.Length > 0,
            CurPlusClosed: protocolHumanCount + closedSlots,
            ClosedSlots: closedSlots,
            MaxPlusClosed: DomainConstants.MaxSessionSlots,
            IsPlaying: room.Battle is not null,
            SessionType: room.SessionType,
            MapId: room.MapId);
    }

    /// <summary>在游戏线程内把当前状态同步到大厅房间列表（未发布的测试房间自动忽略）。</summary>
    public static void SyncLobby(this Room room)
    {
        if (!room.Game.LobbyRooms.Contains(room.SessionId))
        {
            return;
        }

        room.Game.LobbyRooms.Update(room, room.ToRoomEntry());
    }
}
