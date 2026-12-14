using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 4 / 5 / 8 / 30 审计消费（REA 反编译确认，2026-12-11）。
//
// 名字是 opcode_recv.yaml 旧表沿袭，与 EN v18 实际语义不符，保留名字只为
// 避免与上游表分叉；真实语义：
// - op 4（旧名 NewUserConfirmId）：新建角色/账号提交。真正的“确认 ID 可用”
//   是 C→S op 3（不在本批）。两种 payload 形状：
//   A 建角对话框（0x4cdde8，组包 0x4ce178）：CipherStr(ID1) E1(sel1) CipherStr(ID2) E1(sel2)；
//   B 注册对话框（0x4cfb14，组包 0x4cfdf0）：CipherStr(ID) CipherStr(密码) CipherStr CipherStr CipherStr E1。
//   当前登录流程恒回成功、自动建号，建角对话框打不开，真机从未出现。
//   真实逻辑须与“结果码 4 触发建角 + op 3 ConfirmId”一并决策，本批只审计，
//   密码绝不落日志。
// - op 5（旧名 NewUser）：同上建角提交的特性变体（掩码 bit 0x04 开才发，
//   EN 默认走 op 4）：E1(模式 0/1/2) + 1~2 组 (CipherStr(ID) CipherStr(账号标识) E1(sel))。
// - op 8 CrashInfo：单个 Str(崩溃文件全文，可达 25KB)，登录后/进频道时
//   客户端读 %WINDIR% 下崩溃日志上报后删文件（组包 0x6899b8 / 0x6c4a05）。
//   不期待回应；只记字节数，内容不落日志。
// - op 30（旧名 SystemMsg）：NexonClub 对话框 ID/密码提交
//   CipherStr(ID) CipherStr(密码)（组包 0x492e7d）。S→C op 30 活动列表与它无关，
//   不要拿来当回应；密码不落日志。

public sealed record NewUserConfirmIdRequest(
    bool IsShapeA,
    string Id1,
    int Sel1,
    string Id2,
    int Sel2,
    string Id,
    IReadOnlyList<int> RestStringLengths,
    int Tail,
    int RestLength,
    int TotalLength) : IInboundPacket<NewUserConfirmIdRequest>
{
    public static NewUserConfirmIdRequest Parse(ref PacketReader reader)
    {
        // 两种形状靠「按 A 解完是否恰好消费完」区分，需要回退重解：
        // 先把包体取成字节数组，再用子读取器分别试解（原版 markReaderIndex/resetReaderIndex）。
        var payload = reader.ReadRawBytes(reader.Remaining);
        var totalLength = payload.Length;

        var shapeA = new PacketReader(payload);
        var id1 = AuditParse.StringOrEmptyCipher(ref shapeA);
        var sel1 = AuditParse.ByteOrNeg(ref shapeA);
        var id2 = AuditParse.StringOrEmptyCipher(ref shapeA);
        var sel2 = AuditParse.ByteOrNeg(ref shapeA);
        if (shapeA.Remaining == 0 && totalLength > 0)
        {
            return new NewUserConfirmIdRequest(
                true, id1, sel1, id2, sel2, "", [], -1, 0, totalLength);
        }

        var shapeB = new PacketReader(payload);
        var id = AuditParse.StringOrEmptyCipher(ref shapeB);
        // 形状 B 第二串是密码：只记长度不取明文。其余串同样只记长度。
        var restLengths = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            if (shapeB.Remaining >= 2)
            {
                restLengths.Add(AuditParse.CipherStringLengthOrNeg(ref shapeB));
            }
        }

        var tail = AuditParse.ByteOrNeg(ref shapeB);
        return new NewUserConfirmIdRequest(
            false, "", -1, "", -1, id, restLengths, tail, shapeB.Remaining, totalLength);
    }
}

public sealed class NewUserConfirmIdHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<NewUserConfirmIdRequest>
{
    public void Handle(ClientSession session, NewUserConfirmIdRequest request)
    {
        _ = game;
        if (request.IsShapeA)
        {
            logger?.LogInformation(
                "[NewUser] op4 建角提交(形状A) id1='{Id1}' sel1={Sel1} id2='{Id2}' sel2={Sel2} " +
                "from={Remote}（审计消费，未实现建角）",
                request.Id1, request.Sel1, request.Id2, request.Sel2, session.RemoteEndPoint);
        }
        else
        {
            logger?.LogInformation(
                "[NewUser] op4 注册提交(形状B) id='{Id}' 其余串长={RestLengths} tail={Tail} " +
                "剩余={RestLength}B from={Remote}（审计消费，未实现注册）",
                request.Id, AuditLog.List(request.RestStringLengths), request.Tail,
                request.RestLength, session.RemoteEndPoint);
        }
    }
}

// op5 建角提交的单组：ID / 账号标识 / 选择标志。
public sealed record NewUserGroup(string Id, string Account, int Sel);

public sealed record NewUserRequest(
    int Mode,
    IReadOnlyList<NewUserGroup> Groups,
    int RestLength,
    int TotalLength) : IInboundPacket<NewUserRequest>
{
    public static NewUserRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var mode = AuditParse.ByteOrNeg(ref reader);
        var groupCount = mode == 2 ? 2 : 1;
        var groups = new List<NewUserGroup>();
        for (var i = 0; i < groupCount; i++)
        {
            groups.Add(new NewUserGroup(
                AuditParse.StringOrEmptyCipher(ref reader),
                AuditParse.StringOrEmptyCipher(ref reader),
                AuditParse.ByteOrNeg(ref reader)));
        }

        return new NewUserRequest(mode, groups, reader.Remaining, totalLength);
    }
}

public sealed class NewUserHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<NewUserRequest>
{
    public void Handle(ClientSession session, NewUserRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[NewUser] op5 建角提交(特性变体) mode={Mode} {Groups} " +
            "剩余={RestLength}B from={Remote}（审计消费，未实现建角）",
            request.Mode,
            string.Join(" | ", request.Groups.Select(
                g => $"id='{g.Id}' account='{g.Account}' sel={g.Sel}")),
            request.RestLength, session.RemoteEndPoint);
    }
}

// op8 崩溃日志上报：只记包体字节数，内容（可达 25KB）不解码、不落日志。
public sealed record CrashInfoRequest(int PayloadLength) : IInboundPacket<CrashInfoRequest>
{
    public static CrashInfoRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class CrashInfoHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CrashInfoRequest>
{
    public void Handle(ClientSession session, CrashInfoRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[CrashInfo] op8 客户端崩溃日志上报 payload={PayloadLength}B " +
            "from={Remote} playerId={PlayerId}（内容不落日志）",
            request.PayloadLength, session.RemoteEndPoint, session.PlayerId);
    }
}

// op30 NexonClub ID/密码提交：只解 ID，剩余字节含密码、只记长度。
public sealed record SystemMsgRequest(string Id, int RestLength, int TotalLength)
    : IInboundPacket<SystemMsgRequest>
{
    public static SystemMsgRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var id = AuditParse.StringOrEmptyCipher(ref reader);
        return new SystemMsgRequest(id, reader.Remaining, totalLength);
    }
}

public sealed class SystemMsgHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SystemMsgRequest>
{
    public void Handle(ClientSession session, SystemMsgRequest request)
    {
        _ = game;
        logger?.LogInformation(
            "[NexonClub] op30 ID/密码提交 id='{Id}' 剩余={RestLength}B " +
            "from={Remote}（审计消费，密码不落日志，不回包）",
            request.Id, request.RestLength, session.RemoteEndPoint);
    }
}
