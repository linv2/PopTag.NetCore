using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 157 (0x9D): 客户端本地反作弊自检上报 (CA.exe `VCPeerPlayerHackCheck`)
//
// 逆向依据 (`reference/CA.exe.c`):
// - 全客户端只有两个 op 157 发包点, 都在 `VCPeerPlayerHackCheck` 类里:
//   - `sub_5341BA` type = 0: 火焰中长时间未死（连续命中累加、10s 阈值后上报）
//     发 op157(E2(0), E2(本机变量), E2(slot))，然后清零计时。
//   - `sub_5368D6` type = 1: 站在不可行走格 (穿墙/瞬移)，轨迹表 + 10s 阈值后发:
//     E2(1) + E2(本机变量) + E2(slot) + E2(count) + count * (E2(x) + E2(y))。
// - 三个基本字段都是 E2 (2B), 已用 op126 (3×E1 + 1×E2 = 5B) 交叉验证宽度。
// 实测样例: body `A5 69 A5 69 A5 68` → E2 解出 (0, 0, 1) = type0 + reporter0 + slot1。
// 这是纯通知: 真实服务器不回应, 客户端也不等待。服务端只需记账/观察, 不回包。
// 出现本包通常说明「火焰/死亡状态」或「地图阻挡」在客户端与服务端之间不同步, 而不是真有人作弊。
// 宽容语义：包体不足 6B 静默丢弃；type=1 轨迹点最多读 64 个、不足整点即停；
// 未知 type 尾字节记 hex 摘要；尾随字节忽略。
public sealed record HackCheckPoint(int X, int Y);

public sealed record HackCheckReportRequest(
    bool IsWellFormed,
    int Type,
    int ReporterId,
    int Slot,
    IReadOnlyList<HackCheckPoint> Points,
    string UnknownTailHex,
    int RestLength) : IInboundPacket<HackCheckReportRequest>
{
    public const int PayloadLength = 6;
    public const int TypeFlameInvincible = 0;
    public const int TypeBlockedMove = 1;

    // 轨迹点审计上限，与原版一致。
    public const int MaxPoints = 64;

    public static HackCheckReportRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new HackCheckReportRequest(
                false, 0, 0, 0, [], "", reader.Remaining);
        }

        var type = reader.ReadUInt16();
        // 取 CA.exe `sub_687CA5(playerMan, 0)` → playerMan+376 的变量值 (本机方, 实战观测为 0), 仅供诊断。
        var reporterId = reader.ReadUInt16();
        var slot = reader.ReadUInt16();
        var points = new List<HackCheckPoint>();
        var unknownTailHex = "";
        var restLength = -1;
        if (type == TypeBlockedMove)
        {
            var count = reader.Remaining >= 2 ? reader.ReadUInt16() : 0;
            for (var i = 0; i < Math.Clamp(count, 0, MaxPoints); i++)
            {
                if (reader.Remaining < 4)
                {
                    break;
                }

                points.Add(new HackCheckPoint(reader.ReadUInt16(), reader.ReadUInt16()));
            }
        }
        else if (type != TypeFlameInvincible)
        {
            // 未知变体: 记剩余原始字节便于后续逆向, 不抛异常 (避免畸形包断线)。
            restLength = reader.Remaining;
            unknownTailHex = AuditParse.RemainingHex(ref reader);
        }

        return new HackCheckReportRequest(
            true, type, reporterId, slot, points, unknownTailHex,
            restLength >= 0 ? restLength : reader.Remaining);
    }
}

public sealed class HackCheckReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<HackCheckReportRequest>
{
    public void Handle(ClientSession session, HackCheckReportRequest request)
    {
        _ = game;
        _ = session;
        if (!request.IsWellFormed)
        {
            logger?.LogDebug(
                "[op157] 反作弊上报字段不足 (剩余 {RestLength}B), 直接丢弃", request.RestLength);
            return;
        }

        switch (request.Type)
        {
            case HackCheckReportRequest.TypeFlameInvincible:
                logger?.LogDebug(
                    "[op157] 反作弊上报: 槽位 {Slot} 在火焰中超过 10s 仍未死亡 (type=0 疑似无敌) reporter={ReporterId}",
                    request.Slot, request.ReporterId);
                break;
            case HackCheckReportRequest.TypeBlockedMove:
                logger?.LogDebug(
                    "[op157] 反作弊上报: 槽位 {Slot} 疑似穿墙/瞬移 (type=1) reporter={ReporterId} " +
                    "轨迹点={PointCount} {Points}",
                    request.Slot, request.ReporterId, request.Points.Count,
                    string.Join(" ", request.Points.Select(p => $"({p.X},{p.Y})")));
                break;
            default:
                logger?.LogDebug(
                    "[op157] 反作弊上报: 未知 type={Type} reporter={ReporterId} slot={Slot} " +
                    "剩余={RestLength}B {TailHex}",
                    request.Type, request.ReporterId, request.Slot,
                    request.RestLength, request.UnknownTailHex);
                break;
        }
    }
}
