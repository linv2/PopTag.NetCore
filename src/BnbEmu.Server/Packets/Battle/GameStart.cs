using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 一组 UDP 对端地址（大端 IPv4 + 端口）。None(0.0.0.0:0) 为占位：客户端直接返回 null 不建 socket，
// 纯 TCP 部署用它即可；接 UDP 时填真实端点（同槽三组为 NAT 穿透候选表）。
public sealed record UdpEndpoint(int Ip, int Port)
{
    public static readonly UdpEndpoint None = new(0, 0);

    // 由点分四段构造。
    public static UdpEndpoint Of(int a, int b, int c, int d, int port) => new(
        ((a & 0xFF) << 24) | ((b & 0xFF) << 16) | ((c & 0xFF) << 8) | (d & 0xFF),
        port & 0xFFFF);
}

// 开局时某槽位的 UDP 对端表快照；Endpoints 不足 3 组以 None 补齐，多余忽略。
public sealed record GameStartPeer(int SlotId, IReadOnlyList<UdpEndpoint>? Endpoints = null)
{
    public IReadOnlyList<UdpEndpoint> Endpoints { get; init; } =
        Endpoints?.ToArray() ?? Array.Empty<UdpEndpoint>();
}

// 服务端单调毫秒时钟（对应真端 timeGetTime）。op 136 把本值写进 CGameClock，
// op 172 用 timeMs - ClockBaseMs 反算事件相对时刻，两边必须共用同一基准，
// 故开局 handler 取一次值同时传给两包，不要各取一次。
public static class ServerClock
{
    public static int NowMs() => (int)(Environment.TickCount64 & 0xFFFFFFFFL);
}

// S→C op 136：开局令（真端 DoStartGame + UDP 对端表合并版，解析 0x00553AA0）。
// 不含棋盘/地形（地图名与出生点在 op 112）。包体：E4(ClockBaseMs) + E4(SessionKey 局次密钥，
// 低 8 位校验局内包，抓包 0) + E4(TimerASec) + E4(TimerBSec)（秒级时长，客户端写后不读，
// 语义未定案 TODO）+ E1(TickFlag 非 0 固定 30ms tick) + E4/E2 本机 UDP 端点
// + E1(PeerTimeoutSec) + 10 项槽位表（8 槽+客户端多读 2 项）：E1(occupied)，
// occupied 时跟 3 组 (E4 ip + E2 port)。occupied 是名册校验，须与 op 112 参战名单同源。
// Peers 必填无默认：空名册会让客户端删掉所有人，猜默认值只会制造错位。
public sealed record GameStartPacket(
    IReadOnlyList<GameStartPeer> Peers,
    int? ClockBaseMs = null,
    int SessionKey = 0,
    int TimerASec = 0,
    int TimerBSec = 0,
    int TickFlag = 0,
    UdpEndpoint? LocalEndpoint = null,
    int PeerTimeoutSec = 1) : OutboundPacket
{
    // 客户端每槽读的 UDP 对端地址组数。
    public const int UdpPeerEndpoints = 3;

    // 槽位表项数：8 槽 + 客户端多读的 2 项。
    public const int SlotEntries = DomainConstants.MaxSessionSlots + 2;

    public IReadOnlyList<GameStartPeer> Peers { get; init; } = Peers.ToArray();
    public int? ClockBaseMs { get; init; } = ClockBaseMs ?? ServerClock.NowMs();
    public UdpEndpoint LocalEndpoint { get; init; } = LocalEndpoint ?? UdpEndpoint.None;

    // 会话密钥脱敏（只显示是否非零）。
    public override string ToString() =>
        $"GameStartPacket {{ Peers = {Peers.Count}, ClockBaseMs = {ClockBaseMs}, " +
        $"SessionKey = <{(SessionKey == 0 ? "0" : "非零")}>, TimerASec = {TimerASec}, TimerBSec = {TimerBSec}, " +
        $"TickFlag = {TickFlag}, LocalEndpoint = {LocalEndpoint}, PeerTimeoutSec = {PeerTimeoutSec} }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(ClockBaseMs!.Value);
        writer.WriteInt32(SessionKey);
        writer.WriteInt32(TimerASec);
        writer.WriteInt32(TimerBSec);
        writer.WriteByte(TickFlag);
        writer.WriteInt32(LocalEndpoint.Ip);
        writer.WriteUInt16(LocalEndpoint.Port);
        writer.WriteByte(PeerTimeoutSec);

        var bySlot = new Dictionary<int, GameStartPeer>();
        foreach (var peer in Peers)
        {
            if (peer.SlotId is >= 0 and < DomainConstants.MaxSessionSlots)
            {
                bySlot[peer.SlotId] = peer;
            }
        }

        for (var slot = 0; slot < SlotEntries; slot++)
        {
            if (!bySlot.TryGetValue(slot, out var peer))
            {
                writer.WriteByte(0);
                continue;
            }

            writer.WriteByte(1);
            for (var i = 0; i < UdpPeerEndpoints; i++)
            {
                var endpoint = i < peer.Endpoints.Count ? peer.Endpoints[i] : UdpEndpoint.None;
                writer.WriteInt32(endpoint.Ip);
                writer.WriteUInt16(endpoint.Port);
            }
        }
    }
}
