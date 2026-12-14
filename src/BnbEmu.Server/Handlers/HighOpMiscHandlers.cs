using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：杂项段 op 354-400，共 19 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 355 UnknownOp355Req：S→C op341触发后上报配置标志映射代码值（组包 0x4f8a54）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：代码值语义、0x6ce042发送变体未钉死。
public sealed record UnknownOp355Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp355Request>
{
    public static UnknownOp355Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp355Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp355Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp355Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp355Request>
{
    public void Handle(ClientSession session, UnknownOp355Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp355", 355, "S→C op341触发后上报配置标志映射代码值",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 356 UnknownOp356Req：S→C op344触发后上报防篡改混淆整数（组包 0x4f9c59）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：整数代表什么未钉死,敏感只记有无。
public sealed record UnknownOp356Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp356Request>
{
    public static UnknownOp356Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp356Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp356Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp356Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp356Request>
{
    public void Handle(ClientSession session, UnknownOp356Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp356", 356, "S→C op344触发后上报防篡改混淆整数",
            request.ParseFailed ? "payload解析失败" : $"f0Present={(request.Unknown0 >= 0 ? "true" : "false")} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 360 UnknownOp360Req：S→C op346数据外部校验失败时回送校验数据（组包 0x502ae1）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：后随Buffer长度/内容、E4含义未钉死,敏感。
public sealed record UnknownOp360Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp360Request>
{
    public static UnknownOp360Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp360Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp360Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp360Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp360Request>
{
    public void Handle(ClientSession session, UnknownOp360Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp360", 360, "S→C op346数据外部校验失败时回送校验数据",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 361 StringCommandReq：通用字符串命令(聊天未知命令/管理员命令等)（组包 0x4a3519/0x4ef300/0x5cf743）。
// payload 前缀 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：命令集全貌未钉死,含管理员命令敏感只记长度。
public sealed record StringCommandRequest(int String0Length, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<StringCommandRequest>
{
    public static StringCommandRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new StringCommandRequest(string0Length, string1Length, reader.Remaining, totalLength, true);
        }

        return new StringCommandRequest(string0Length, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class StringCommandHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<StringCommandRequest>
{
    public void Handle(ClientSession session, StringCommandRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "StringCommand", 361, "通用字符串命令(聊天未知命令/管理员命令等)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 362 UnknownOp362Req：S→C op78处理中配置开启时附带空包（组包 0x4f800e）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与S→C同号关系未钉死。
public sealed record UnknownOp362Request(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp362Request>
{
    public static UnknownOp362Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new UnknownOp362Request(reader.Remaining, totalLength, true);
        }

        return new UnknownOp362Request(reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp362Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp362Request>
{
    public void Handle(ClientSession session, UnknownOp362Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp362", 362, "S→C op78处理中配置开启时附带空包",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 375 UseItemType39Req：使用'类(0x27)物品分支0发送（组包 0x654888）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E4恒0语义未钉死。
public sealed record UseItemType39Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UseItemType39Request>
{
    public static UseItemType39Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UseItemType39Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UseItemType39Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UseItemType39Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UseItemType39Request>
{
    public void Handle(ClientSession session, UseItemType39Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UseItemType39", 375, "使用'类(0x27)物品分支0发送",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 381 UseItemType39AltReq：使用'类物品分支2发送（组包 0x654888）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E4恒2语义未钉死。
public sealed record UseItemType39AltRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UseItemType39AltRequest>
{
    public static UseItemType39AltRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UseItemType39AltRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new UseItemType39AltRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UseItemType39AltHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UseItemType39AltRequest>
{
    public void Handle(ClientSession session, UseItemType39AltRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UseItemType39Alt", 381, "使用'类物品分支2发送",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 382 UnknownOp382Req：上传三类ID列表(后随逗号拼接Str分块)（组包 0x448996/0x448b05/0x448c57）。
// payload 前缀 E1 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：三类列表是什么、E4参数未钉死,审计只解前缀。
public sealed record UnknownOp382Request(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp382Request>
{
    public static UnknownOp382Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp382Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp382Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp382Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp382Request>
{
    public void Handle(ClientSession session, UnknownOp382Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp382", 382, "上传三类ID列表(后随逗号拼接Str分块)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 383 DualLoginPinReq：登录阶段弹窗提交3个两位数（组包 0x61df10）。
// payload 前缀 E1 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：是否校验码未钉死,敏感只记有无。
public sealed record DualLoginPinRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DualLoginPinRequest>
{
    public static DualLoginPinRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new DualLoginPinRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new DualLoginPinRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class DualLoginPinHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DualLoginPinRequest>
{
    public void Handle(ClientSession session, DualLoginPinRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DualLoginPin", 383, "登录阶段弹窗提交3个两位数",
            request.ParseFailed ? "payload解析失败" : $"f0Present={(request.Unknown0 >= 0 ? "true" : "false")} f1Present={(request.Unknown1 >= 0 ? "true" : "false")} f2Present={(request.Unknown2 >= 0 ? "true" : "false")} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 384 DualLoginPin2Req：两组标志+3个两位数提交（组包 0x61e08d）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：两组对应1P/2P仅推测,敏感,审计只解前缀。
public sealed record DualLoginPin2Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DualLoginPin2Request>
{
    public static DualLoginPin2Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new DualLoginPin2Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new DualLoginPin2Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class DualLoginPin2Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DualLoginPin2Request>
{
    public void Handle(ClientSession session, DualLoginPin2Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DualLoginPin2", 384, "两组标志+3个两位数提交",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 385 DualLoginSubmitReq：两组标志+字符串提交(疑账号/密码)（组包 0x61f738）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：Str是ID还是密码未钉死,敏感,审计只解前缀。
public sealed record DualLoginSubmitRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DualLoginSubmitRequest>
{
    public static DualLoginSubmitRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new DualLoginSubmitRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new DualLoginSubmitRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class DualLoginSubmitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DualLoginSubmitRequest>
{
    public void Handle(ClientSession session, DualLoginSubmitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DualLoginSubmit", 385, "两组标志+字符串提交(疑账号/密码)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 391 UnknownOp391Req：列表UI选中条目首次发送（组包 0x4b1ced）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：列表类型与E4含义未钉死。
public sealed record UnknownOp391Request(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp391Request>
{
    public static UnknownOp391Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var unknown1 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp391Request(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp391Request(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp391Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp391Request>
{
    public void Handle(ClientSession session, UnknownOp391Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp391", 391, "列表UI选中条目首次发送(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 392 UnknownOp392Req：UI切换时发送E2值（组包 0x48ca60/0x49c40f）。
// payload 前缀 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E2语义未钉死。
public sealed record UnknownOp392Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp392Request>
{
    public static UnknownOp392Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp392Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp392Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp392Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp392Request>
{
    public void Handle(ClientSession session, UnknownOp392Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp392", 392, "UI切换时发送E2值",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 394 UnknownOp394Req：参数有效时发送空包（组包 0x4f8c47）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：语义未钉死。
public sealed record UnknownOp394Request(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp394Request>
{
    public static UnknownOp394Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new UnknownOp394Request(reader.Remaining, totalLength, true);
        }

        return new UnknownOp394Request(reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp394Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp394Request>
{
    public void Handle(ClientSession session, UnknownOp394Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp394", 394, "参数有效时发送空包",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 395 UnknownOp395Req：UI命令8000-8066映射发送（组包 0x6cf2da）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：命令区功能(表情/动作?)未钉死。
public sealed record UnknownOp395Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp395Request>
{
    public static UnknownOp395Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp395Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp395Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp395Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp395Request>
{
    public void Handle(ClientSession session, UnknownOp395Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp395", 395, "UI命令8000-8066映射发送",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 397 UnknownOp397Req：两处以0/1发送(stage相关)（组包 0x5019ca/0x6b02f5）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：0/1语义未钉死。
public sealed record UnknownOp397Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp397Request>
{
    public static UnknownOp397Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp397Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp397Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp397Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp397Request>
{
    public void Handle(ClientSession session, UnknownOp397Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp397", 397, "两处以0/1发送(stage相关)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 398 UnknownOp398Req：UI初始化末尾发送（组包 0x676e73）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E4语义未钉死。
public sealed record UnknownOp398Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp398Request>
{
    public static UnknownOp398Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp398Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp398Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp398Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp398Request>
{
    public void Handle(ClientSession session, UnknownOp398Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp398", 398, "UI初始化末尾发送",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 399 UseLevelUpTreasureReq：使用升级宝物类物品（组包 0x654888）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：参数来源未钉死。
public sealed record UseLevelUpTreasureRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UseLevelUpTreasureRequest>
{
    public static UseLevelUpTreasureRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UseLevelUpTreasureRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UseLevelUpTreasureRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UseLevelUpTreasureHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UseLevelUpTreasureRequest>
{
    public void Handle(ClientSession session, UseLevelUpTreasureRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UseLevelUpTreasure", 399, "使用升级宝物类物品",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 400 TradeSubmitReq：交易UI命令6000提交两字符串（组包 0x5e19ad）。
// payload 前缀 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：两Str内容未钉死,敏感只记长度。
public sealed record TradeSubmitRequest(int String0Length, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<TradeSubmitRequest>
{
    public static TradeSubmitRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new TradeSubmitRequest(string0Length, string1Length, reader.Remaining, totalLength, true);
        }

        return new TradeSubmitRequest(string0Length, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class TradeSubmitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TradeSubmitRequest>
{
    public void Handle(ClientSession session, TradeSubmitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "TradeSubmit", 400, "交易UI命令6000提交两字符串",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
