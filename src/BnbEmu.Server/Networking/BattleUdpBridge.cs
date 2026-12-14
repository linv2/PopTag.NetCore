using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Networking;

/// <summary>
/// 局内 UDP Peer 协议编解码器（对应 CA.exe CUDPPeerMan::Recv sub_6E3D27 与
/// CGameStage::OnUDPPacket sub_54C3E8 / CSendPacketUDP degree=0），对照原 BattleUdpCodec。
/// 帧分层：外层 MTUDP [u8 totalLen][payload][u8 crc8]（totalLen = payload+1，全帧 CRC8 余数为 0）；
/// Peer 头 2B：[0x00, slot] 保活探测，[0x01, senderSlot] 后跟内层局内包；
/// 内层明文包（degree=0）：u16 BE type=0（8B 移动）/ type=3（26B 带速度移动），
/// check = (sessionKey&amp;0xFF)^(userId&amp;0xFF)，
/// packed = (slot&amp;0xF)|((posX&amp;0x3FF)&lt;&lt;4)|((posY&amp;0x3FF)&lt;&lt;14)|((action&amp;0xFF)&lt;&lt;24)。
/// </summary>
public static class BattleUdpCodec
{
    public const int PeerTypeProbe = 0;
    public const int PeerTypeData = 1;
    public const int InnerTypeMove = 0;
    public const int InnerTypeMoveVelocity = 3;
    public const int MovePacketLength = 8;
    public const int MoveVelocityPacketLength = 26;

    /// <summary>解码出的 Peer 帧（Probe / Move / OtherData 三态）。</summary>
    public abstract record DecodedPeerFrame
    {
        public sealed record Probe(int SlotId) : DecodedPeerFrame;

        public sealed record Move(
            int SenderSlot, int InnerType, int Check, int SlotId,
            int PosX, int PosY, int Action, int Seq) : DecodedPeerFrame;

        public sealed record OtherData(int SenderSlot, int InnerType) : DecodedPeerFrame;
    }

    public static int ComputeCheckByte(int sessionKey, int userId) => (sessionKey ^ userId) & 0xFF;

    public static int PackPositionWord(int slotId, int posX, int posY, int action) =>
        (slotId & 0xF) | ((posX & 0x3FF) << 4) | ((posY & 0x3FF) << 14) | ((action & 0xFF) << 24);

    public static byte[] WrapMtudpFrame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length is < 1 or > 254)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), $"MTUDP payload size out of range: {payload.Length}");
        }

        var frame = new byte[payload.Length + 2];
        frame[0] = (byte)(payload.Length + 1);
        payload.CopyTo(frame.AsSpan(1));
        frame[^1] = (byte)Crc8.Update(0, frame.AsSpan(0, payload.Length + 1));
        return frame;
    }

    public static byte[] EncodeProbeFrame(int slotId) =>
        WrapMtudpFrame([(byte)PeerTypeProbe, (byte)(slotId & 0xFF)]);

    public static byte[] EncodeMoveFrame(
        int slotId, int userId, int posX, int posY, int action, int seq, int sessionKey = 0)
    {
        var packed = PackPositionWord(slotId, posX, posY, action);
        var payload = new byte[2 + MovePacketLength];
        payload[0] = PeerTypeData;
        payload[1] = (byte)(slotId & 0xFF);
        // u16 BE innerType = 0（payload[2..3] 已为 0）
        payload[4] = (byte)ComputeCheckByte(sessionKey, userId);
        // u32 LE packed
        payload[5] = (byte)packed;
        payload[6] = (byte)(packed >> 8);
        payload[7] = (byte)(packed >> 16);
        payload[8] = (byte)(packed >> 24);
        payload[9] = (byte)(seq & 0xFF);
        return WrapMtudpFrame(payload);
    }

    /// <summary>解析一个 UDP 数据报中包含的所有合法 MTUDP 帧（遵循客户端 CRC 失败即丢弃余部的约定）。</summary>
    public static IReadOnlyList<DecodedPeerFrame> DecodeDatagram(ReadOnlySpan<byte> raw)
    {
        var results = new List<DecodedPeerFrame>();
        var offset = 0;
        while (offset < raw.Length)
        {
            if (raw.Length - offset < 2)
            {
                break;
            }

            var totalLength = raw[offset];
            var frameLength = totalLength + 1;
            if (totalLength < 2 || offset + frameLength > raw.Length)
            {
                break;
            }

            if (Crc8.Update(0, raw.Slice(offset, frameLength)) != 0)
            {
                break;
            }

            var payloadLength = totalLength - 1;
            if (DecodePeerPayload(raw.Slice(offset + 1, payloadLength)) is { } frame)
            {
                results.Add(frame);
            }

            offset += frameLength;
        }

        return results;
    }

    private static DecodedPeerFrame? DecodePeerPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 2)
        {
            return null;
        }

        var peerType = payload[0];
        var peerSlot = payload[1];
        switch (peerType)
        {
            case PeerTypeProbe:
                return new DecodedPeerFrame.Probe(peerSlot);
            case PeerTypeData:
            {
                var inner = payload[2..];
                if (inner.Length < 2)
                {
                    return null;
                }

                var innerType = (inner[0] << 8) | inner[1];
                if (innerType == InnerTypeMove && inner.Length == MovePacketLength)
                {
                    return DecodeMove(peerSlot, innerType, inner, seqOffset: 7);
                }

                if (innerType == InnerTypeMoveVelocity && inner.Length == MoveVelocityPacketLength)
                {
                    return DecodeMove(peerSlot, innerType, inner, seqOffset: 25);
                }

                return new DecodedPeerFrame.OtherData(peerSlot, innerType);
            }
            default:
                return null;
        }
    }

    private static DecodedPeerFrame.Move DecodeMove(
        int peerSlot, int innerType, ReadOnlySpan<byte> inner, int seqOffset)
    {
        var packed = inner[3] | (inner[4] << 8) | (inner[5] << 16) | (inner[6] << 24);
        return new DecodedPeerFrame.Move(
            SenderSlot: peerSlot,
            InnerType: innerType,
            Check: inner[2],
            SlotId: packed & 0xF,
            PosX: (packed >> 4) & 0x3FF,
            PosY: (packed >> 14) & 0x3FF,
            Action: (packed >> 24) & 0xFF,
            Seq: inner[seqOffset]);
    }
}

/// <summary>
/// 单机版局内 UDP 通道桥接器（对照原 netty/BattleUdpBridge.kt，Room/BattleSession 经 IBattleRoom 解耦）：
/// 每槽位 0..7 绑定独立本地 UDP 端口（battleUdpBasePort + slot，默认 3840..3847），
/// 避免多 Bot 共用同一 IP:port 触发客户端同址合并导致后续 Bot 槽被静默丢包；
/// 从 3839 握手包或 3840+ 局内包学习真人端点，为 Bot 提供 Probe/Move 出口，
/// 真人帧在多真人时按目标槽中继，NAT 不通时从 3839 握手端口兜底补发。
/// </summary>
public sealed class BattleUdpBridge : IHostedService, IDisposable
{
    public const int DefaultBattleUdpPort = 3840;
    private const long NatFallbackStaleMs = 5_000;

    private readonly GameContext _game;
    private readonly ILogger<BattleUdpBridge>? _logger;
    private readonly ConcurrentDictionary<int, UdpClient> _clientsByPort = new();
    private readonly ConcurrentDictionary<int, IPEndPoint> _endpointsByUserId = new();
    private readonly ConcurrentDictionary<int, long> _lastBattleFrameByUserId = new();
    private UdpClient? _defaultClient;
    private UdpClient? _handshakeClient;
    private CancellationTokenSource? _stopSource;
    private readonly List<Task> _receiveLoops = [];
    private int _loggedFirstReceive;
    private int _loggedFirstSend;
    private int _loggedNatFallback;

    public BattleUdpBridge(GameContext game, ILogger<BattleUdpBridge>? logger = null)
    {
        _game = game;
        _logger = logger;
    }

    private AppConfig Config => _game.Config;

    public int BasePort => Config.Network.BattleUdpBasePort;

    /// <summary>所有局内 Bot 槽位监听的本地 UDP 端口（默认 3840..3847）。</summary>
    public IReadOnlyList<int> BattleUdpPorts =>
        Enumerable.Range(0, ServerConstants.MaxSessionSlots).Select(i => BasePort + i).ToArray();

    public int PortForSlot(int slotId) => BasePort + (slotId & 7);

    /// <summary>
    /// 3839 握手端口（basePort-1）：异地客户端局内帧到 3840+ 可能被 NAT/代理挡，
    /// 但到 3839 的握手通；op136 peers 三端点中放一个 3839，服务端也从 3839 回帧。
    /// </summary>
    public int HandshakePort => BasePort - 1;

    /// <summary>最近学到的真人端点（单人模式；多人按 userId 查表）。</summary>
    public IPEndPoint? HumanEndpoint { get; private set; }

    /// <summary>最近一次收到真人局内帧（3840+）的时刻（Unix ms）；0 = 本局从未收到。</summary>
    public long LastHumanBattleFrameAtMs { get; private set; }

    /// <summary>当前兜底出口的本地端口（应恒为 HandshakePort）。</summary>
    public int? HandshakeChannelPort =>
        (_handshakeClient?.Client.LocalEndPoint as IPEndPoint)?.Port;

    /// <summary>
    /// 3839 通道上区分局内 MTUDP 帧与登录握手包：局内帧 totalLen 只可能是
    /// 探测 3 / 移动 11 / 带速度移动 29 且 CRC 校验通过；握手包 totalLen≈31。
    /// </summary>
    public static bool IsBattleDatagram(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 4)
        {
            return false;
        }

        var totalLength = raw[0];
        if (totalLength is not (3 or 11 or 29) || raw.Length != totalLength + 1)
        {
            return false;
        }

        return BattleUdpCodec.DecodeDatagram(raw).Count > 0;
    }

    /// <summary>局内 Bot UDP 宿主机 IPv4 四元组（默认 127.0.0.1，Config.yaml network.battleUdpHost）。</summary>
    public int[] ConfiguredHostOctets()
    {
        var parts = Config.Network.BattleUdpHost.Trim().Split('.');
        if (parts.Length == 4)
        {
            var octets = parts
                .Select(p => int.TryParse(p, out var v) && v is >= 0 and <= 255 ? v : -1)
                .ToArray();
            if (octets.All(v => v >= 0))
            {
                return octets;
            }
        }

        return [127, 0, 0, 1];
    }

    /// <summary>指定房间内所有真人玩家的 UDP 端点（按槽位顺序）；学不到时回落单人端点。</summary>
    public IReadOnlyList<IPEndPoint> HumanEndpointsForRoom(IBattleRoom room)
    {
        if (!room.HasBattle)
        {
            return HumanEndpoint is null ? [] : [HumanEndpoint];
        }

        var endpoints = new List<IPEndPoint>();
        for (var slot = 0; slot < ServerConstants.MaxSessionSlots; slot++)
        {
            if (room.HumanUserIdAtSlot(slot) is { } userId
                && _endpointsByUserId.TryGetValue(userId, out var endpoint))
            {
                endpoints.Add(endpoint);
            }
        }

        return endpoints.Count > 0 ? endpoints : HumanEndpoint is null ? [] : [HumanEndpoint];
    }

    /// <summary>
    /// 登记 3839 握手通道为 NAT 兜底出口。握手路由同时绑 3839 与 4849（china），
    /// 只认 HandshakePort——4849 后注册覆盖 3839 会让兜底帧来源不对被异地客户端丢弃（实测）。
    /// </summary>
    public bool RegisterHandshakeChannel(UdpClient client)
    {
        var port = (client.Client.LocalEndPoint as IPEndPoint)?.Port;
        if (port != HandshakePort)
        {
            return false;
        }

        _handshakeClient = client;
        return true;
    }

    /// <summary>
    /// 是否需要 NAT 兜底：开局后真人局内帧迟迟不来（握手正常但 3840+ 一帧未到，
    /// Bot 帧从 3840+slot 发出被客户端 NAT/代理丢弃），此时同时从 3839 握手端口补发一份。
    /// </summary>
    public bool NeedsNatFallback(long nowMs = -1)
    {
        nowMs = nowMs < 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : nowMs;
        return LastHumanBattleFrameAtMs == 0 || nowMs - LastHumanBattleFrameAtMs > NatFallbackStaleMs;
    }

    /// <summary>按接收人判断兜底：异地双人时一人帧到达不能关掉另一人的兜底。</summary>
    public bool NeedsNatFallbackFor(int userId, long nowMs = -1)
    {
        nowMs = nowMs < 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : nowMs;
        return !_lastBattleFrameByUserId.TryGetValue(userId, out var last)
            || nowMs - last > NatFallbackStaleMs;
    }

    public void ResetSessionEndpoints()
    {
        HumanEndpoint = null;
        _endpointsByUserId.Clear();
        ResetBattleLogFlags();
    }

    public void ResetBattleLogFlags()
    {
        _loggedFirstReceive = 0;
        _loggedFirstSend = 0;
        _loggedNatFallback = 0;
        LastHumanBattleFrameAtMs = 0;
        _lastBattleFrameByUserId.Clear();
    }

    /// <summary>真人局内帧（3840+）到达时调用，关闭 NAT 兜底补发。</summary>
    public void NoteHumanBattleFrame(long nowMs = -1, int? userId = null)
    {
        nowMs = nowMs < 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : nowMs;
        LastHumanBattleFrameAtMs = nowMs;
        if (userId is { } id)
        {
            _lastBattleFrameByUserId[id] = nowMs;
        }
    }

    /// <summary>记录或更新真人客户端的局内 UDP 地址（3839 握手包或 3840+ 局内包触发）。</summary>
    public void LearnHumanEndpoint(IPEndPoint sender, string source, int? userId = null)
    {
        var previous = HumanEndpoint;
        HumanEndpoint = sender;
        if (userId is { } id and not 0)
        {
            _endpointsByUserId[id] = sender;
        }

        if (!Equals(previous, sender))
        {
            _logger?.LogInformation("[BattleUDP] 学习真人 UDP 端点: {Sender} (source={Source})", sender, source);
        }
    }

    /// <summary>
    /// 处理一个局内 MTUDP 数据报。入口两条：3840+ 中继端口（正常路径）与 3839 握手端口
    /// （异地客户端只能走 3839 时）；后者中继给房内所有其他真人，来源 3839 与注册 peers 一致客户端才认。
    /// </summary>
    public void HandleBattleDatagram(byte[] raw, IPEndPoint sender, int? localPort, UdpClient ingress)
    {
        var frames = BattleUdpCodec.DecodeDatagram(raw);
        if (frames.Count == 0)
        {
            if (Config.DebugMode)
            {
                _logger?.LogDebug("[BattleUDP] 丢弃非法 MTUDP 帧 from={Sender} port={Port} len={Length}",
                    sender, localPort, raw.Length);
            }

            return;
        }

        var senderSlot = -1;
        foreach (var frame in frames)
        {
            senderSlot = frame switch
            {
                BattleUdpCodec.DecodedPeerFrame.Probe probe => probe.SlotId,
                BattleUdpCodec.DecodedPeerFrame.Move move => move.SenderSlot,
                _ => senderSlot,
            };
            if (senderSlot >= 0)
            {
                break;
            }
        }

        var room = ResolveRoom(sender, senderSlot);
        if (room is null)
        {
            if (Config.DebugMode)
            {
                _logger?.LogDebug("[BattleUDP] 无法定位发包房间 from={Sender} slot={Slot}, 丢弃", sender, senderSlot);
            }

            return;
        }

        int? senderUserId = null;
        if (room.HasBattle && senderSlot is >= 0 and < ServerConstants.MaxSessionSlots
            && room.HumanUserIdAtSlot(senderSlot) is { } humanUserId)
        {
            _endpointsByUserId[humanUserId] = sender;
            senderUserId = humanUserId;
        }

        // 3839 入口不关兜底：入站到 3840+ 是否通仍未知，补发继续。
        if (localPort != HandshakePort)
        {
            NoteHumanBattleFrame(userId: senderUserId);
        }

        LearnHumanEndpoint(sender, $"udp{localPort ?? DefaultBattleUdpPort}");
        if (Interlocked.Exchange(ref _loggedFirstReceive, 1) == 0)
        {
            _logger?.LogInformation(
                "[BattleUDP] 收到首帧真人局内 UDP: from={Sender} localPort={Port} frames={Count}",
                sender, localPort, frames.Count);
        }

        if (room.HasBattle)
        {
            if (localPort == HandshakePort)
            {
                foreach (var (targetUserId, target) in HumanEndpointsWithUserId(room))
                {
                    if (targetUserId is not null && targetUserId == senderUserId)
                    {
                        continue;
                    }

                    if (Equals(target, sender))
                    {
                        continue;
                    }

                    SendRaw(ingress, raw, target);
                }
            }
            else
            {
                var targetSlot = (localPort ?? -1) - BasePort;
                if (targetSlot is >= 0 and < ServerConstants.MaxSessionSlots
                    && room.HumanUserIdAtSlot(targetSlot) is { } targetUserId
                    && _endpointsByUserId.TryGetValue(targetUserId, out var target)
                    && !Equals(target, sender))
                {
                    var relayClient = senderSlot is >= 0 and < ServerConstants.MaxSessionSlots
                        ? ClientForSlot(senderSlot) ?? ingress
                        : ingress;
                    SendRaw(relayClient, raw, target);
                    SendViaHandshakeFallback(raw, target, targetUserId);
                }
            }
        }

        room.Post(() =>
        {
            if (!room.HasBattle)
            {
                return;
            }

            foreach (var frame in frames)
            {
                switch (frame)
                {
                    case BattleUdpCodec.DecodedPeerFrame.Probe:
                        room.OnHumanUdpProbe(sender);
                        SendHumanCrossProbes(room);
                        break;
                    case BattleUdpCodec.DecodedPeerFrame.Move move:
                        room.OnHumanUdpMove(move.SlotId, move.PosX, move.PosY, move.Action);
                        break;
                    case BattleUdpCodec.DecodedPeerFrame.OtherData other:
                        if (Config.DebugMode)
                        {
                            _logger?.LogDebug("[BattleUDP] 忽略非移动局内包 slot={Slot} innerType={Type}",
                                other.SenderSlot, other.InnerType);
                        }

                        break;
                }
            }
        });
    }

    /// <summary>
    /// 按发包人定位其所在房间（有进行中对局的房间才算）：
    /// 1) 发包人 TCP 远端 IP 与房内真人连线 IP 一致（同一 NAT 出口）；
    /// 2) 只有一间房在进行对局；3) 只有一间房在该槽位上有真人。
    /// 三者都不命中返回 null（丢弃，不广播到别的房间）。
    /// </summary>
    private IBattleRoom? ResolveRoom(IPEndPoint sender, int slotId)
    {
        var rooms = _game.Rooms.OfType<IBattleRoom>().Where(r => r.HasBattle).ToArray();
        if (rooms.Length == 0)
        {
            return null;
        }

        var byAddress = rooms.FirstOrDefault(room =>
            room.UniqueClients.Any(client =>
                client.RemoteEndPoint is { } remote && remote.Address.Equals(sender.Address)));
        if (byAddress is not null)
        {
            return byAddress;
        }

        if (rooms.Length == 1)
        {
            return rooms[0];
        }

        var bySlot = rooms.Where(room =>
            slotId is >= 0 and < ServerConstants.MaxSessionSlots
            && room.HumanUserIdAtSlot(slotId) is not null).ToArray();
        return bySlot.Length == 1 ? bySlot[0] : null;
    }

    public bool SendProbe(int slotId, IPEndPoint? target = null, int? userId = null)
    {
        var client = ClientForSlot(slotId);
        var address = target ?? HumanEndpoint;
        if (client is null || address is null)
        {
            return false;
        }

        var bytes = BattleUdpCodec.EncodeProbeFrame(slotId);
        SendRaw(client, bytes, address);
        SendViaHandshakeFallback(bytes, address, userId);
        return true;
    }

    /// <summary>给指定房间内所有真人发 Bot 保活探测（多人时不能只发给最后一个人）。</summary>
    public bool SendProbeToRoom(IBattleRoom room, int slotId)
    {
        var sent = false;
        foreach (var (userId, target) in HumanEndpointsWithUserId(room))
        {
            sent = SendProbe(slotId, target, userId) || sent;
        }

        return sent;
    }

    public bool SendBotMove(
        int slotId, int userId, int posX, int posY, int action, int seq,
        int sessionKey = 0, IPEndPoint? target = null, int? targetUserId = null)
    {
        var client = ClientForSlot(slotId);
        var address = target ?? HumanEndpoint;
        if (client is null || address is null)
        {
            return false;
        }

        var bytes = BattleUdpCodec.EncodeMoveFrame(slotId, userId, posX, posY, action, seq, sessionKey);
        if (Interlocked.Exchange(ref _loggedFirstSend, 1) == 0)
        {
            var fromPort = (client.Client.LocalEndPoint as IPEndPoint)?.Port;
            _logger?.LogInformation(
                "[BattleUDP] 发出首帧 Bot Move: slot={Slot} fromPort={Port} -> {Target} pos=({X},{Y}) action={Action} seq={Seq}",
                slotId, fromPort, address, posX, posY, action, seq);
        }

        SendRaw(client, bytes, address);
        SendViaHandshakeFallback(bytes, address, targetUserId);
        return true;
    }

    /// <summary>给指定房间内所有真人发 Bot 移动帧（多人时不能只发给最后一个人）。</summary>
    public bool SendBotMoveToRoom(
        IBattleRoom room, int slotId, int userId, int posX, int posY, int action, int seq, int sessionKey = 0)
    {
        var sent = false;
        foreach (var (targetUserId, target) in HumanEndpointsWithUserId(room))
        {
            sent = SendBotMove(slotId, userId, posX, posY, action, seq, sessionKey, target, targetUserId) || sent;
        }

        return sent;
    }

    /// <summary>
    /// 真人交叉探测的 (发出方槽, 接收方槽, 接收方当前端点) 组合；纯计算，不发包。
    /// 只在多真人（≥2）对局里非空；接收方端点未学到时该对组合跳过。
    /// </summary>
    public IReadOnlyList<(int FromSlot, int ToSlot, IPEndPoint Target)> HumanCrossProbePairs(IBattleRoom room)
    {
        if (room.IsBattleDestroyed)
        {
            return [];
        }

        var humans = new List<(int Slot, int UserId)>();
        for (var slot = 0; slot < ServerConstants.MaxSessionSlots; slot++)
        {
            if (room.HumanUserIdAtSlot(slot) is { } userId)
            {
                humans.Add((slot, userId));
            }
        }

        if (humans.Count < 2)
        {
            return [];
        }

        // 有 Bot 时也发交叉探测：异地双人+Bot 实测 Bot 帧没激活异地端，不能假设 Bot 探测覆盖真人对端。
        var pairs = new List<(int, int, IPEndPoint)>();
        foreach (var (fromSlot, _) in humans)
        {
            foreach (var (toSlot, toUserId) in humans)
            {
                if (fromSlot == toSlot)
                {
                    continue;
                }

                if (_endpointsByUserId.TryGetValue(toUserId, out var target))
                {
                    pairs.Add((fromSlot, toSlot, target));
                }
            }
        }

        return pairs;
    }

    /// <summary>
    /// 真人交叉探测：每对真人 (A,B) 从 B 的中继端口给 A 发内层 slot=B 的探测帧，反之亦然。
    /// 同一组合每局只发一次（ClaimHumanCrossProbe 把关，端点变化时重新发）。
    /// </summary>
    public bool SendHumanCrossProbes(IBattleRoom room)
    {
        var sent = false;
        foreach (var (fromSlot, toSlot, target) in HumanCrossProbePairs(room))
        {
            if (!room.ClaimHumanCrossProbe(fromSlot, toSlot, target))
            {
                continue;
            }

            int? targetUserId = null;
            foreach (var (userId, endpoint) in _endpointsByUserId)
            {
                if (Equals(endpoint, target))
                {
                    targetUserId = userId;
                    break;
                }
            }

            sent = SendProbe(fromSlot, target, targetUserId) || sent;
        }

        return sent;
    }

    /// <summary>
    /// 3839 握手探测投递：只唤醒发包人所在房间的 Bot（发包人不在任何房间时唤醒全部，保持单机行为）。
    /// </summary>
    public void ProbeAllBattles(IPEndPoint sender)
    {
        var rooms = _game.Rooms.OfType<IBattleRoom>().Where(r => r.HasBattle).ToArray();
        var own = rooms.Where(room =>
            room.UniqueClients.Any(client =>
                client.RemoteEndPoint is { } remote && remote.Address.Equals(sender.Address))).ToArray();
        foreach (var room in own.Length > 0 ? own : rooms)
        {
            room.Post(() =>
            {
                if (!room.HasBattle)
                {
                    return;
                }

                room.OnHumanUdpProbe(sender);
                // 握手后对端端点刚学到：多真人对局补发一次真人交叉探测。
                SendHumanCrossProbes(room);
            });
        }
    }

    private IReadOnlyList<(int? UserId, IPEndPoint Target)> HumanEndpointsWithUserId(IBattleRoom room)
    {
        if (!room.HasBattle)
        {
            return HumanEndpoint is null ? [] : [(null, HumanEndpoint)];
        }

        var list = new List<(int?, IPEndPoint)>();
        for (var slot = 0; slot < ServerConstants.MaxSessionSlots; slot++)
        {
            if (room.HumanUserIdAtSlot(slot) is { } userId
                && _endpointsByUserId.TryGetValue(userId, out var endpoint))
            {
                list.Add((userId, endpoint));
            }
        }

        return list.Count > 0 ? list : HumanEndpoint is null ? [] : [(null, HumanEndpoint)];
    }

    private UdpClient? ClientForSlot(int slotId) =>
        _clientsByPort.TryGetValue(PortForSlot(slotId), out var client) ? client : _defaultClient;

    private void SendViaHandshakeFallback(byte[] bytes, IPEndPoint address, int? userId = null)
    {
        var needed = userId is { } id ? NeedsNatFallbackFor(id) : NeedsNatFallback();
        if (!needed || _handshakeClient is null)
        {
            return;
        }

        if (Interlocked.Exchange(ref _loggedNatFallback, 1) == 0)
        {
            _logger?.LogWarning("[BattleUDP] 真人局内帧未达，Bot 帧同时从 3839 握手端口兜底补发 -> {Target}", address);
        }

        SendRaw(_handshakeClient, bytes.ToArray(), address);
    }

    private void SendRaw(UdpClient client, byte[] bytes, IPEndPoint target)
    {
        try
        {
            client.Send(bytes, bytes.Length, target);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            if (Config.DebugMode)
            {
                _logger?.LogWarning("[BattleUDP] Send to {Target} error: {Message}", target, ex.Message);
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        foreach (var port in BattleUdpPorts)
        {
            var client = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            client.Client.EnableBroadcast = true;
            _clientsByPort[port] = client;
            _defaultClient ??= client;
            _logger?.LogInformation("Bind to UDP port: {Port} (battle relay)", port);
            _receiveLoops.Add(ReceiveLoopAsync(client, port, _stopSource.Token));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopSource?.Cancel();
        foreach (var client in _clientsByPort.Values)
        {
            client.Dispose();
        }

        _clientsByPort.Clear();
        try
        {
            await Task.WhenAll(_receiveLoops).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _logger?.LogWarning("局内 UDP 接收循环未在时限内结束: {Message}", ex.Message);
        }
    }

    public void Dispose()
    {
        _stopSource?.Dispose();
        foreach (var client in _clientsByPort.Values)
        {
            client.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(UdpClient client, int localPort, CancellationToken stopToken)
    {
        while (!stopToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(stopToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            if (result.Buffer.Length >= 2)
            {
                HandleBattleDatagram(result.Buffer, result.RemoteEndPoint, localPort, client);
            }
        }
    }
}

/// <summary>
/// UDP 握手路由（对照原 NettyServer.HandlerRouterUDP）：绑 3839 与 4849（china）。
/// 局内 MTUDP 帧走 3839 入口转交 BattleUdpBridge；握手包 [len][opcode][payload][crc8]
/// 按 opcode 0/1/11 学习真人端点、唤醒 Bot 探测，op0 回 op2 确认。
/// </summary>
public sealed class UdpHandshakeServer : IHostedService, IDisposable
{
    private const int CrcLengthUdp = 1;

    private readonly GameContext _game;
    private readonly BattleUdpBridge _bridge;
    private readonly ILogger<UdpHandshakeServer>? _logger;
    private readonly List<UdpClient> _clients = [];
    private readonly List<Task> _receiveLoops = [];
    private CancellationTokenSource? _stopSource;

    public UdpHandshakeServer(
        GameContext game, BattleUdpBridge bridge, ILogger<UdpHandshakeServer>? logger = null)
    {
        _game = game;
        _bridge = bridge;
        _logger = logger;
    }

    /// <summary>实际绑定端口（启动后有效）。</summary>
    public IReadOnlyList<int> BoundPorts =>
        _clients.Select(c => ((IPEndPoint)c.Client.LocalEndPoint!).Port).ToArray();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // 3839（= battleUdpBasePort-1）与 4849（china）；基端口改动时 3839 随之移动，去重绑定。
        foreach (var port in new[] { _bridge.HandshakePort, ServerConstants.ChinaUdpHandshakePort }.Distinct())
        {
            var client = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            client.Client.EnableBroadcast = true;
            _clients.Add(client);
            _bridge.RegisterHandshakeChannel(client);
            _logger?.LogInformation("Bind to UDP port: {Port} (handshake)", port);
            _receiveLoops.Add(ReceiveLoopAsync(client, port, _stopSource.Token));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopSource?.Cancel();
        foreach (var client in _clients)
        {
            client.Dispose();
        }

        try
        {
            await Task.WhenAll(_receiveLoops).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _logger?.LogWarning("UDP 握手接收循环未在时限内结束: {Message}", ex.Message);
        }
    }

    public void Dispose()
    {
        _stopSource?.Dispose();
        foreach (var client in _clients)
        {
            client.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(UdpClient client, int localPort, CancellationToken stopToken)
    {
        while (!stopToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(stopToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            HandleDatagram(client, localPort, result.Buffer, result.RemoteEndPoint);
        }
    }

    /// <summary>处理一个握手通道数据报（internal 供测试直投）。</summary>
    internal void HandleDatagram(UdpClient client, int localPort, byte[] raw, IPEndPoint sender)
    {
        // 局内 MTUDP 帧走 3839 入口（op136 peers 含 3839 端点，异地 NAT 只放行此口）。
        if (BattleUdpBridge.IsBattleDatagram(raw))
        {
            _bridge.HandleBattleDatagram(raw, sender, _bridge.HandshakePort, client);
            return;
        }

        if (raw.Length < 1)
        {
            return;
        }

        var length = raw[0];
        if (raw.Length - 1 < length || raw.Length < 2)
        {
            return;
        }

        var opcode = raw[1];
        if (_game.Config.DebugMode)
        {
            _logger?.LogDebug("{Opcode} | 0x{OpcodeHex} | UDP Recv from {Sender}: len={Length}",
                opcode, opcode.ToString("X"), sender, raw.Length);
        }

        // CUDPPacketDispatcher::OnUDPPacket
        switch (opcode)
        {
            case 0:
            {
                var userId = ReadHandshakeUserId(raw);
                _bridge.LearnHumanEndpoint(sender, "udp3839/op0", userId);
                _bridge.ProbeAllBattles(sender);
                // CWaitForLoginDlg::OnAckUDPCommunication
                SendUdp(client, sender, 2);
                break;
            }
            case 1:
            {
                var userId = ReadHandshakeUserId(raw);
                _bridge.LearnHumanEndpoint(sender, "udp3839/op1", userId);
                _bridge.ProbeAllBattles(sender);
                break;
            }
            case 11:
            {
                var userId = ReadHandshakeUserId(raw);
                _bridge.LearnHumanEndpoint(sender, "udp3839/op11", userId);
                _bridge.ProbeAllBattles(sender);
                break;
            }
            default:
                break;
        }
    }

    /// <summary>
    /// 3839 握手包载荷里的 userId：首字节长度、次字节 opcode，其后 0x01 前缀，
    /// 再 4 字节 BE u32 userId（实测两客户端仅第 5 字节不同，对应 10000/10001）。
    /// </summary>
    internal static int ReadHandshakeUserId(ReadOnlySpan<byte> raw)
    {
        // 原版在读完 [len][opcode] 后：跳 1B 前缀读 BE int；不足 1+4+crc 回 0。
        var payload = raw.Length >= 2 ? raw[2..] : [];
        if (payload.Length < 1 + 4 + CrcLengthUdp)
        {
            return 0;
        }

        return (payload[1] << 24) | (payload[2] << 16) | (payload[3] << 8) | payload[4];
    }

    /// <summary>发送 UDP 握手包：[size][opcode][payload][CRC8(key=0)]，size 回填为含头总长（不含 CRC）。</summary>
    internal void SendUdp(UdpClient client, IPEndPoint target, int opcode, ReadOnlySpan<byte> payload = default)
    {
        var packet = new byte[2 + payload.Length + CrcLengthUdp];
        packet[0] = (byte)(2 + payload.Length);
        packet[1] = (byte)opcode;
        payload.CopyTo(packet.AsSpan(2));
        packet[^1] = (byte)Crc8.Update(0, packet.AsSpan(0, packet.Length - 1));
        try
        {
            client.Send(packet, packet.Length, target);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            if (_game.Config.DebugMode)
            {
                _logger?.LogWarning("[UDP] Send to {Target} error: {Message}", target, ex.Message);
            }
        }
    }
}
