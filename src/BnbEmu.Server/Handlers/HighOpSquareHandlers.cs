using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：广场段 op 364-390，共 20 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 364 SquareEnterReq：广场加载界面初始化后请求进入广场（组包 0x63f0b3）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：是否兼作数据请求未钉死。
public sealed record SquareEnterRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareEnterRequest>
{
    public static SquareEnterRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new SquareEnterRequest(reader.Remaining, totalLength, true);
        }

        return new SquareEnterRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class SquareEnterHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareEnterRequest>
{
    public void Handle(ClientSession session, SquareEnterRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareEnter", 364, "广场加载界面初始化后请求进入广场",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 365 SquareEnterReadyReq：收到广场名单数据后回送就绪确认（组包 0x6423d8）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：就绪确认还是后续数据请求未钉死。
public sealed record SquareEnterReadyRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareEnterReadyRequest>
{
    public static SquareEnterReadyRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new SquareEnterReadyRequest(reader.Remaining, totalLength, true);
        }

        return new SquareEnterReadyRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class SquareEnterReadyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareEnterReadyRequest>
{
    public void Handle(ClientSession session, SquareEnterReadyRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareEnterReady", 365, "收到广场名单数据后回送就绪确认",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 366 SquareLeaveReq：清理广场状态后通知离开广场（组包 0x63ae6d/0x68d84e）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：各触发分支是否同一语义未钉死。
public sealed record SquareLeaveRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareLeaveRequest>
{
    public static SquareLeaveRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new SquareLeaveRequest(reader.Remaining, totalLength, true);
        }

        return new SquareLeaveRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class SquareLeaveHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareLeaveRequest>
{
    public void Handle(ClientSession session, SquareLeaveRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareLeave", 366, "清理广场状态后通知离开广场",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 367 SquareObjectSyncReq：批量刷出广场对象队列条目（组包 0x6391fa）。
// payload 前缀 E2 E4 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：无。未钉死点：字段宽度/对象类型未钉死,审计只解前缀。
public sealed record SquareObjectSyncRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareObjectSyncRequest>
{
    public static SquareObjectSyncRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareObjectSyncRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new SquareObjectSyncRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareObjectSyncHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareObjectSyncRequest>
{
    public void Handle(ClientSession session, SquareObjectSyncRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareObjectSync", 367, "批量刷出广场对象队列条目",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 368 SquareObjectStateReq：刷出广场槽位未上报对象状态（组包 0x6392b8）。
// payload 前缀 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：无。未钉死点：字段宽度/含义未钉死,审计只解前缀。
public sealed record SquareObjectStateRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareObjectStateRequest>
{
    public static SquareObjectStateRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareObjectStateRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new SquareObjectStateRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareObjectStateHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareObjectStateRequest>
{
    public void Handle(ClientSession session, SquareObjectStateRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareObjectState", 368, "刷出广场槽位未上报对象状态",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 369 SquareChatReq：广场内发送聊天文本（组包 0x6376a7）。
// payload 前缀 E1 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1是频道还是广场编号未钉死;聊天敏感只记长度。
public sealed record SquareChatRequest(int Unknown0, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareChatRequest>
{
    public static SquareChatRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var string1Length = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareChatRequest(unknown0, string1Length, reader.Remaining, totalLength, true);
        }

        return new SquareChatRequest(unknown0, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareChatHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareChatRequest>
{
    public void Handle(ClientSession session, SquareChatRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareChat", 369, "广场内发送聊天文本",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 370 SquareObjectRemoveReq：上报广场对象槽位清除(8B原始打包)（组包 0x639168）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：无。未钉死点：四u16字段含义及变换未钉死,审计记原始字节数。
public sealed record SquareObjectRemoveRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareObjectRemoveRequest>
{
    public static SquareObjectRemoveRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new SquareObjectRemoveRequest(reader.Remaining, totalLength, true);
        }

        return new SquareObjectRemoveRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class SquareObjectRemoveHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareObjectRemoveRequest>
{
    public void Handle(ClientSession session, SquareObjectRemoveRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareObjectRemove", 370, "上报广场对象槽位清除(8B原始打包)",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 371 SquarePlayerMoveReq：广场内角色移动/动作上报（组包 0x63a802/0x63a94b）。
// payload 前缀 E2 E1 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1方向/动作、两E2含义未钉死。
public sealed record SquarePlayerMoveRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquarePlayerMoveRequest>
{
    public static SquarePlayerMoveRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquarePlayerMoveRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new SquarePlayerMoveRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class SquarePlayerMoveHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquarePlayerMoveRequest>
{
    public void Handle(ClientSession session, SquarePlayerMoveRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquarePlayerMove", 371, "广场内角色移动/动作上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 372 SquarePositionReq：广场内超时1500ms补报位置/状态（组包 0x63a605）。
// payload 前缀 E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：无。未钉死点：字段含义未钉死。
public sealed record SquarePositionRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquarePositionRequest>
{
    public static SquarePositionRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquarePositionRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new SquarePositionRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class SquarePositionHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquarePositionRequest>
{
    public void Handle(ClientSession session, SquarePositionRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquarePosition", 372, "广场内超时1500ms补报位置/状态",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 373 SquareDominoIgniteReq：广场多米诺点火请求（组包 0x63d3ad）。
// payload 前缀 E2 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E2本人ID、E1×2格坐标为推断。
public sealed record SquareDominoIgniteRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareDominoIgniteRequest>
{
    public static SquareDominoIgniteRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareDominoIgniteRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new SquareDominoIgniteRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareDominoIgniteHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareDominoIgniteRequest>
{
    public void Handle(ClientSession session, SquareDominoIgniteRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareDominoIgnite", 373, "广场多米诺点火请求",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 374 SquareDominoPlaceReq：广场多米诺放置上报（组包 0x637445）。
// payload 前缀 E2 E4 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E2/E4含义、E1×2是否坐标未钉死。
public sealed record SquareDominoPlaceRequest(int Unknown0, int Unknown1, int Unknown2, int Unknown3, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareDominoPlaceRequest>
{
    public static SquareDominoPlaceRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
            unknown3 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareDominoPlaceRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, true);
        }

        return new SquareDominoPlaceRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareDominoPlaceHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareDominoPlaceRequest>
{
    public void Handle(ClientSession session, SquareDominoPlaceRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareDominoPlace", 374, "广场多米诺放置上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 376 UnknownOp376Req：广场UI命令(条件满足才发包)（组包 0x63f76c）。
// payload 前缀 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E2含义与本地分支语义未钉死。
public sealed record UnknownOp376Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp376Request>
{
    public static UnknownOp376Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp376Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp376Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp376Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp376Request>
{
    public void Handle(ClientSession session, UnknownOp376Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp376", 376, "广场UI命令(条件满足才发包)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 377 SquareRequestReq：广场请求(守卫拒绝并提示)（组包 0x63d297）。
// payload 前缀 E2 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：两E2含义未钉死。
public sealed record SquareRequestRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareRequestRequest>
{
    public static SquareRequestRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareRequestRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new SquareRequestRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareHandlerHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareRequestRequest>
{
    public void Handle(ClientSession session, SquareRequestRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareRequest", 377, "广场请求(守卫拒绝并提示)(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 378 SquarePlayWithYouReplyReq：PlayWithYou邀请弹窗结果上报（组包 0x640715）。
// payload 前缀 E2 E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1结果码对应、第二E2含义未钉死。
public sealed record SquarePlayWithYouReplyRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquarePlayWithYouReplyRequest>
{
    public static SquarePlayWithYouReplyRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquarePlayWithYouReplyRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new SquarePlayWithYouReplyRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class SquarePlayWithYouReplyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquarePlayWithYouReplyRequest>
{
    public void Handle(ClientSession session, SquarePlayWithYouReplyRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquarePlayWithYouReply", 378, "PlayWithYou邀请弹窗结果上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 380 UnknownOp380Req：广场UI上报二元组列表（组包 0x63ca62）。
// payload 前缀 E1 E1 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：二元组语义及前导E1未钉死,审计只解前缀。
public sealed record UnknownOp380Request(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp380Request>
{
    public static UnknownOp380Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp380Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp380Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp380Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp380Request>
{
    public void Handle(ClientSession session, UnknownOp380Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp380", 380, "广场UI上报二元组列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 386 SquareEnterSubmitReq：广场进入请求(防重发标志)（组包 0x506cc0）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：拦截条件语义未钉死。
public sealed record SquareEnterSubmitRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareEnterSubmitRequest>
{
    public static SquareEnterSubmitRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new SquareEnterSubmitRequest(reader.Remaining, totalLength, true);
        }

        return new SquareEnterSubmitRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class SquareEnterSubmitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareEnterSubmitRequest>
{
    public void Handle(ClientSession session, SquareEnterSubmitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareEnterSubmit", 386, "广场进入请求(防重发标志)(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 387 SquareLeaveReportReq：重置广场状态切回大厅后发送（组包 0x68e9e3）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E4含义未钉死。
public sealed record SquareLeaveReportRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareLeaveReportRequest>
{
    public static SquareLeaveReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareLeaveReportRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new SquareLeaveReportRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareLeaveReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareLeaveReportRequest>
{
    public void Handle(ClientSession session, SquareLeaveReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareLeaveReport", 387, "重置广场状态切回大厅后发送",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 388 SquareDialogRequestReq：广场弹窗链确认后发送（组包 0x63ed68）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：E1含义、独立通道未钉死。
public sealed record SquareDialogRequestRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareDialogRequestRequest>
{
    public static SquareDialogRequestRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareDialogRequestRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new SquareDialogRequestRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareDialogHandlerHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareDialogRequestRequest>
{
    public void Handle(ClientSession session, SquareDialogRequestRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareDialogRequest", 388, "广场弹窗链确认后发送(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 389 SquareDialogCancelReq：广场弹窗链返回时改发此包（组包 0x63ad89）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：是否取消语义、E1含义未钉死。
public sealed record SquareDialogCancelRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareDialogCancelRequest>
{
    public static SquareDialogCancelRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareDialogCancelRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new SquareDialogCancelRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareDialogCancelHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareDialogCancelRequest>
{
    public void Handle(ClientSession session, SquareDialogCancelRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareDialogCancel", 389, "广场弹窗链返回时改发此包(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 390 SquareTeamReportReq：广场倒计时结束按组上报（组包 0x64b267）。
// payload 前缀 E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1队伍/颜色、独立通道未钉死。
public sealed record SquareTeamReportRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SquareTeamReportRequest>
{
    public static SquareTeamReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SquareTeamReportRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new SquareTeamReportRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class SquareTeamReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SquareTeamReportRequest>
{
    public void Handle(ClientSession session, SquareTeamReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SquareTeamReport", 390, "广场倒计时结束按组上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
