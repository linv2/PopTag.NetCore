using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 158–162 审计消费（REA 反编译确认，2026-12-11）。
//
// 名字是 opcode_recv.yaml 旧表（TW/CN）遗留，EN v18 实际语义不同，
// 保留名字只为避免与上游表分叉；真实语义：
// - op 158（旧名 CreateObjReq）：房间准备阶段空包请求（组包 0x51b9de，
//   配置项 43 门控，发送后置等待锁=3 由 S→C op 111 清除，与点开始同级；
//   具体按钮/配置含义未钉死）。S→C 158 是地图幽灵刷出，与它无关，
//   绝不能回显。风险：真触发时审计消费会让房间 UI 等 op 111 卡住，
//   但证据不足以猜着回 StartGame 链。
// - op 159（旧名 DestroyObjReq）：对 S→C 278 的对象坐标应答
//   E1(a) E1(b) E2(x) E2(y)（组包 0x54aa60，分发器 0x55a4d8 case 278）。
//   服务端从不发 S278 就不会收到它。S→C 159 是 BomberDie，无关勿回显。
// - op 160（旧名 EatBulaReq）：实为 Wriggle（怪物争霸）控制
//   E2(cmd) + 按命令尾字段：cmd5 位置上报 E1(slot) E2(id) E2(x) E2(y)；
//   cmd7 创建结果 E1(slot) E2(id) E1(success)；cmd11 字段未钉死。
//   真实广播须变换经 S→C 284 且依赖整套 Wriggle 回合机器，
//   单独转发无意义，待 Wriggle 模式立项移植（PopTag 有字段级蓝本）。
// - op 161（旧名 TakeHouseReq）：实为 Wriggle 怪物个体动作
//   E2(id) E2(action) + 按 action 尾字段（13 个组包点）。
//   真实广播变换经 S→C 151（action 11 须变换为死亡 3，绝不原样回显），
//   同 op 160 待整链立项。S→C 161 是 Bula 连击计数，无关勿回显。
// - op 162（旧名 ShobuariReq）：AI 对战吃道具（S→C 143 处理 0x5973c4）
//   后条件满足时回发 E1(slot) E2(gridX) E2(gridY)。S→C 162 是复活类包，
//   格式与 C162 对不上、官方变换未知，勿猜广播。

public sealed record CreateObjRequest(int PayloadLength) : IInboundPacket<CreateObjRequest>
{
    public static CreateObjRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class CreateObjHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CreateObjRequest>
{
    public void Handle(ClientSession session, CreateObjRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[op158] 房间阶段空包请求 payload={PayloadLength}B stage={Stage} " +
            "from={Remote} playerId={PlayerId}" +
            "（审计消费；客户端在等 S111，语义未钉死未回应）",
            request.PayloadLength, session.Stage, session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record DestroyObjRequest(
    int UnknownA, int UnknownB, int X, int Y, int RestLength)
    : IInboundPacket<DestroyObjRequest>
{
    public static DestroyObjRequest Parse(ref PacketReader reader)
    {
        var unknownA = AuditParse.ByteOrNeg(ref reader);
        var unknownB = AuditParse.ByteOrNeg(ref reader);
        var x = AuditParse.UInt16OrNeg(ref reader);
        var y = AuditParse.UInt16OrNeg(ref reader);
        return new DestroyObjRequest(unknownA, unknownB, x, y, reader.Remaining);
    }
}

public sealed class DestroyObjHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DestroyObjRequest>
{
    public void Handle(ClientSession session, DestroyObjRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[op159] 对象坐标应答 a={UnknownA} b={UnknownB} x={X} y={Y} 剩余={RestLength}B " +
            "from={Remote} playerId={PlayerId}（审计消费）",
            request.UnknownA, request.UnknownB, request.X, request.Y, request.RestLength,
            session.RemoteEndPoint, session.PlayerId);
    }
}

// op160 Wriggle 控制：cmd5 位置上报 / cmd7 创建结果 / 其余命令尾字节 hex 审计。
public sealed record EatBulaRequest(
    int Cmd,
    int Slot,
    int Id,
    int X,
    int Y,
    int Success,
    string UnknownTailHex,
    int RestLength) : IInboundPacket<EatBulaRequest>
{
    public const int CmdPositionReport = 5;
    public const int CmdCreateResult = 7;

    public static EatBulaRequest Parse(ref PacketReader reader)
    {
        var cmd = AuditParse.UInt16OrNeg(ref reader);
        var slot = -1;
        var id = -1;
        var x = -1;
        var y = -1;
        var success = -1;
        var unknownTailHex = "";
        var restLength = -1;
        switch (cmd)
        {
            case CmdPositionReport:
                slot = AuditParse.ByteOrNeg(ref reader);
                id = AuditParse.UInt16OrNeg(ref reader);
                x = AuditParse.UInt16OrNeg(ref reader);
                y = AuditParse.UInt16OrNeg(ref reader);
                break;
            case CmdCreateResult:
                slot = AuditParse.ByteOrNeg(ref reader);
                id = AuditParse.UInt16OrNeg(ref reader);
                success = AuditParse.ByteOrNeg(ref reader);
                break;
            default:
                restLength = reader.Remaining;
                unknownTailHex = AuditParse.RemainingHex(ref reader);
                break;
        }

        return new EatBulaRequest(
            cmd, slot, id, x, y, success, unknownTailHex,
            restLength >= 0 ? restLength : reader.Remaining);
    }
}

public sealed class EatBulaHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<EatBulaRequest>
{
    public void Handle(ClientSession session, EatBulaRequest request)
    {
        _ = game;
        var detail = request.Cmd switch
        {
            EatBulaRequest.CmdPositionReport =>
                $"位置上报 slot={request.Slot} id={request.Id} x={request.X} y={request.Y}",
            EatBulaRequest.CmdCreateResult =>
                $"创建结果 slot={request.Slot} id={request.Id} success={request.Success}",
            _ => $"未钉死命令 尾字节={request.UnknownTailHex}",
        };
        logger?.LogInformation(
            "[Wriggle] op160 控制 cmd={Cmd} {Detail} 剩余={RestLength}B " +
            "from={Remote} playerId={PlayerId}（审计消费，Wriggle 未立项）",
            request.Cmd, detail, request.RestLength,
            session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record TakeHouseRequest(int Id, int Action, int RestLength)
    : IInboundPacket<TakeHouseRequest>
{
    public static TakeHouseRequest Parse(ref PacketReader reader)
    {
        var id = AuditParse.UInt16OrNeg(ref reader);
        var action = AuditParse.UInt16OrNeg(ref reader);
        return new TakeHouseRequest(id, action, reader.Remaining);
    }
}

public sealed class TakeHouseHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TakeHouseRequest>
{
    public void Handle(ClientSession session, TakeHouseRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[Wriggle] op161 怪物动作 id={Id} action={Action} 尾长={RestLength}B " +
            "from={Remote} playerId={PlayerId}（审计消费，Wriggle 未立项）",
            request.Id, request.Action, request.RestLength,
            session.RemoteEndPoint, session.PlayerId);
    }
}

public sealed record ShobuariRequest(int Slot, int GridX, int GridY, int RestLength)
    : IInboundPacket<ShobuariRequest>
{
    public static ShobuariRequest Parse(ref PacketReader reader)
    {
        var slot = AuditParse.ByteOrNeg(ref reader);
        var gridX = AuditParse.UInt16OrNeg(ref reader);
        var gridY = AuditParse.UInt16OrNeg(ref reader);
        return new ShobuariRequest(slot, gridX, gridY, reader.Remaining);
    }
}

public sealed class ShobuariHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ShobuariRequest>
{
    public void Handle(ClientSession session, ShobuariRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[op162] AI 对战吃道具上报 slot={Slot} grid=({GridX},{GridY}) 剩余={RestLength}B " +
            "from={Remote} playerId={PlayerId}（审计消费，变换未钉死）",
            request.Slot, request.GridX, request.GridY, request.RestLength,
            session.RemoteEndPoint, session.PlayerId);
    }
}
