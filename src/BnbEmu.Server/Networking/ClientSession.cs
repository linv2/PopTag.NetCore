using System.Net;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Networking;

/// <summary>
/// 房间的网络层视图（与 Game.Room 解耦）：Game 模块的 Room 实现本接口，
/// 网络/UDP 层只依赖此形状。RoomId 为房间号，Clients 为房内真人会话。
/// </summary>
public interface IRoom
{
    int RoomId { get; }
    IReadOnlyCollection<ClientSession> Clients { get; }
}

/// <summary>
/// 带对局的房间视图（BattleUdpBridge 中继/探测定位用）。
/// HumanUserIdAtSlot：该槽为真人时返回 userId，Bot/空槽返回 null。
/// Post：把动作投递到房间串行上下文（原 Room.post）。
/// ClaimHumanCrossProbe：同一 (fromSlot,toSlot,target) 组合每局只发一次交叉探测，端点变化时重新发。
/// </summary>
public interface IBattleRoom : IRoom
{
    bool HasBattle { get; }
    bool IsBattleDestroyed { get; }
    IReadOnlyCollection<ClientSession> UniqueClients { get; }
    int? HumanUserIdAtSlot(int slotId);
    void Post(Action action);
    void OnHumanUdpProbe(IPEndPoint sender);
    void OnHumanUdpMove(int slotId, int posX, int posY, int action);
    bool ClaimHumanCrossProbe(int fromSlot, int toSlot, IPEndPoint target);
}

/// <summary>
/// 一条客户端 TCP 连接的会话（对照原 netty/ClientSocket.kt 的状态字段）。
/// Send 线程安全：帧编码与写出在内部锁下串行化，保证 seq 步进与线上顺序一致；
/// 业务状态字段（PlayerId/Stage 等）只应在游戏逻辑线程读写。
/// </summary>
public class ClientSession
{
    private readonly object _sendLock = new();
    private readonly Func<OutboundPacket, int> _sendOpcodeResolver;
    private readonly Action<byte[]> _writeFrame;
    private readonly Action _closeTransport;
    private int _sendSeq = FrameCodec.InitialSeq;
    private volatile bool _connected = true;

    /// <param name="game">所属游戏上下文。</param>
    /// <param name="sendOpcodeResolver">出站实体 → opcode（PacketRegistry 提供，未注册抛异常）。</param>
    /// <param name="writeFrame">把整帧字节写到传输层（TCP 流/测试记录）。</param>
    /// <param name="closeTransport">关闭底层传输。</param>
    /// <param name="localPort">本连接的本地监听端口（3838 english / 3848 china；测试会话为 null）。</param>
    /// <param name="remoteEndPoint">对端地址（UDP 房间定位按 IP 匹配用）。</param>
    public ClientSession(
        GameContext game,
        Func<OutboundPacket, int> sendOpcodeResolver,
        Action<byte[]> writeFrame,
        Action closeTransport,
        int? localPort = null,
        IPEndPoint? remoteEndPoint = null)
    {
        Game = game;
        _sendOpcodeResolver = sendOpcodeResolver;
        _writeFrame = writeFrame;
        _closeTransport = closeTransport;
        LocalPort = localPort;
        RemoteEndPoint = remoteEndPoint;
        IsChinaClient = localPort == ServerConstants.ChinaTcpPort;
    }

    public GameContext Game { get; }

    /// <summary>当前连线绑定的玩家 ID（仅会话引用，档案本体由 PlayerService 统一管理）。</summary>
    public int? PlayerId { get; set; }

    /// <summary>客户端当前舞台 id（CMainSystem::SetStage 参数，默认大厅 11）。</summary>
    public int Stage { get; set; } = ServerConstants.LobbyStageId;

    /// <summary>进入商城前的舞台；点返回时按它决定回大厅(11)还是回房间(12)。</summary>
    public int ShopReturnStage { get; set; } = ServerConstants.LobbyStageId;

    /// <summary>
    /// 是否 nation=china 客户端。判定：连入 china 端口（3848，banner Ver=63），
    /// 或首连 op0 载荷 30B（english 22B，china 多两个 E4；AskFirstSession 里置位）。
    /// 影响首推插入 op61、op1/op7 通告端口用 3848。
    /// </summary>
    public bool IsChinaClient { get; set; }

    /// <summary>本连接的本地监听端口；未绑定（测试内存会话）时为 null。</summary>
    public int? LocalPort { get; }

    public IPEndPoint? RemoteEndPoint { get; }

    public bool IsConnected => _connected;

    /// <summary>该连接当前所在的房间（Game 模块维护赋值；多房间共存时按槽位绑定定位）。</summary>
    public IRoom? Room { get; set; }

    /// <summary>下一帧发送 seq（诊断/测试用）。</summary>
    public int NextSendSeq
    {
        get
        {
            lock (_sendLock)
            {
                return _sendSeq;
            }
        }
    }

    /// <summary>
    /// 发送握手 banner（明文帧，占 seq=40），连接建立后由 TcpGameServer 调用一次，
    /// 之后所有 Send 走加密帧（seq 从 43 起）。
    /// </summary>
    public void SendBanner(int version)
    {
        lock (_sendLock)
        {
            if (!_connected)
            {
                return;
            }

            var frame = FrameCodec.EncodeBanner(version);
            _writeFrame(frame);
            OnFrameWritten(frame);
            _sendSeq += FrameCodec.SeqDelta;
        }
    }

    /// <summary>串行发送一个或多个出站包（整批在同一锁内编码写出，顺序与调用一致）。</summary>
    public void Send(params OutboundPacket[] packets)
    {
        lock (_sendLock)
        {
            if (!_connected)
            {
                return;
            }

            foreach (var packet in packets)
            {
                var opcode = _sendOpcodeResolver(packet);
                var frame = FrameCodec.EncodeServerFrame(packet, opcode, _sendSeq);
                _writeFrame(frame);
                OnPacketSent(packet);
                OnFrameWritten(frame);
                _sendSeq += FrameCodec.SeqDelta;
            }
        }
    }

    /// <summary>关闭连接（幂等）；断线清理回调由 TcpGameServer 在传输关闭后触发。</summary>
    public void Close()
    {
        if (!_connected)
        {
            return;
        }

        _connected = false;
        _closeTransport();
    }

    /// <summary>包已编码写出的观察钩子（测试会话记录用）。</summary>
    protected virtual void OnPacketSent(OutboundPacket packet)
    {
    }

    /// <summary>整帧已写出的观察钩子（测试会话记录用，含 banner）。</summary>
    protected virtual void OnFrameWritten(byte[] frame)
    {
    }

    /// <summary>传输层已断开时由 TcpGameServer 标记（不重复触发关闭动作）。</summary>
    internal void MarkDisconnected() => _connected = false;
}

/// <summary>
/// 测试用内存会话：记录已发包实体与整帧字节，不走真实网络。
/// opcode 解析默认用包名哈希占位——需要真实 opcode 断言时传入 PacketRegistry 的解析器。
/// </summary>
public sealed class TestClientSession : ClientSession
{
    private readonly List<OutboundPacket> _sentPackets = [];
    private readonly List<byte[]> _sentFrames = [];

    public TestClientSession(GameContext game, Func<OutboundPacket, int>? sendOpcodeResolver = null)
        : base(
            game,
            sendOpcodeResolver ?? (_ => 0),
            frame => { },
            () => { })
    {
    }

    /// <summary>已发送的包实体（按序）。</summary>
    public IReadOnlyList<OutboundPacket> SentPackets => _sentPackets;

    /// <summary>已发送的整帧字节（按序，含 banner）。</summary>
    public IReadOnlyList<byte[]> SentFrames => _sentFrames;

    public void ClearSent()
    {
        _sentPackets.Clear();
        _sentFrames.Clear();
    }

    protected override void OnPacketSent(OutboundPacket packet) => _sentPackets.Add(packet);

    protected override void OnFrameWritten(byte[] frame) => _sentFrames.Add(frame);
}
