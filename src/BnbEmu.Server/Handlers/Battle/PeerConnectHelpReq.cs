using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 150 / op 148: 局内 P2P 对端连接求助包（一级 / 二级升级）
//
// REA 静态分析确认 (CA.exe EN v18):
// - 对端状态机 `0x6E3491` 在局内 UDP 对端连接 6001ms 未建立时，
//   客户端经 TCP 发 op 150 求助，payload 只有 `E1(槽位)`（组包 `0x64F894`）。
// - 再等 6 秒仍未建立，发 op 148 二级升级，payload
//   `E1(槽位) E4(毫秒时间戳) E1(10)`。op 148 旧名 DropObstacleReq 是误命名，
//   与障碍物无关。
// - 真机时序吻合：双人局开局后恒 +6.4s 发 op 150、+12s 发 op 148；
//   1 真人 + Bot 局不发（Bot 对端由服务端探测应答，连接能建立）。
//   2026-12-11 移动中继修复后未再观察到——它是对端 UDP 不通的现成探针。
//
// 处理：只记审计日志，不回包。官方服务器可能转发 S→C op 125 给对端
// （分发器 case 0x7D 处理与发送后本地标记对称，高置信推测），
// 待真机再现时确认后再决定是否实现转发。
public sealed record PeerConnectHelpRequest(int Slot, int RestLength)
    : IInboundPacket<PeerConnectHelpRequest>
{
    public static PeerConnectHelpRequest Parse(ref PacketReader reader)
    {
        var slot = AuditParse.ByteOrNeg(ref reader);
        return new PeerConnectHelpRequest(slot, reader.Remaining);
    }
}

public sealed class PeerConnectHelpHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<PeerConnectHelpRequest>
{
    public void Handle(ClientSession session, PeerConnectHelpRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[PeerHelp] op150 一级求助 slot={Slot} from={Remote} " +
            "playerId={PlayerId}（局内对端 UDP 6s 未建立）",
            request.Slot, session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record PeerConnectHelpRequest2(int Slot, int TimestampMs, int Tail, int RestLength)
    : IInboundPacket<PeerConnectHelpRequest2>
{
    public static PeerConnectHelpRequest2 Parse(ref PacketReader reader)
    {
        var slot = AuditParse.ByteOrNeg(ref reader);
        var timestampMs = AuditParse.Int32OrNeg(ref reader);
        var tail = AuditParse.ByteOrNeg(ref reader);
        return new PeerConnectHelpRequest2(slot, timestampMs, tail, reader.Remaining);
    }
}

public sealed class PeerConnectHelpHandler2(GameContext game, ILogger? logger = null)
    : IPacketHandler<PeerConnectHelpRequest2>
{
    public void Handle(ClientSession session, PeerConnectHelpRequest2 request)
    {
        _ = game;
        logger?.LogInformation(
            "[PeerHelp] op148 二级求助 slot={Slot} ts={TimestampMs} tail={Tail} " +
            "from={Remote} playerId={PlayerId}（局内对端 UDP 12s 未建立）",
            request.Slot, request.TimestampMs, request.Tail,
            session.RemoteEndPoint, session.PlayerId);
    }
}
