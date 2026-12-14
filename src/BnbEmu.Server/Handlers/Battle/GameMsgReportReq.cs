using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 142: 局内事件队列上报 (CGameMsgCache 按槽队列 flush)
//
// REA 静态分析确认组包/flush 路径 (CA.exe EN v18):
// - payload `E1(槽) E2(short) E1(int) E1(int)`。
// - 真机样本一例：拾取道具后 216ms 发出，还原值 (0, 51, 1, 4)。
// - 队列生产者与字段语义静态未钉死；不要按 S→C MovableBoxMove 结构解析。
//
// 处理：只记审计日志攒样本，不回包。样本够了再定语义与是否需要广播。
// 容错解码：字段不足填 -1（原版 readableBytes 守卫）。
public sealed record GameMsgReportRequest(
    int Slot, int UnknownA, int UnknownB, int UnknownD, int RestLength)
    : IInboundPacket<GameMsgReportRequest>
{
    public static GameMsgReportRequest Parse(ref PacketReader reader)
    {
        var slot = AuditParse.ByteOrNeg(ref reader);
        var unknownA = AuditParse.UInt16OrNeg(ref reader);
        var unknownB = AuditParse.ByteOrNeg(ref reader);
        var unknownD = AuditParse.ByteOrNeg(ref reader);
        return new GameMsgReportRequest(slot, unknownA, unknownB, unknownD, reader.Remaining);
    }
}

public sealed class GameMsgReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GameMsgReportRequest>
{
    public void Handle(ClientSession session, GameMsgReportRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[GameMsg] op142 局内事件上报 slot={Slot} a={UnknownA} b={UnknownB} d={UnknownD} " +
            "from={Remote} playerId={PlayerId}",
            request.Slot, request.UnknownA, request.UnknownB, request.UnknownD,
            session.RemoteEndPoint, session.PlayerId);
    }
}
