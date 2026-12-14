using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：公会段 op 332-393，共 23 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 332 GuildInfoByTypeReq：公会界面打开/页签切换按类型与公会ID请求信息（组包 0x6001f2/0x60b7bc）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1类型枚举未钉死。
public sealed record GuildInfoByTypeRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInfoByTypeRequest>
{
    public static GuildInfoByTypeRequest Parse(ref PacketReader reader)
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
            return new GuildInfoByTypeRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildInfoByTypeRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInfoByTypeHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInfoByTypeRequest>
{
    public void Handle(ClientSession session, GuildInfoByTypeRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInfoByType", 332, "公会界面打开/页签切换按类型与公会ID请求信息",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 333 GuildMemberListReq：按公会名与偏移分页请求成员列表（组包 0x5f9028/0x5f971c）。
// payload 前缀 S E4 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：两E1含义未钉死(末E1恒0)。
public sealed record GuildMemberListRequest(int String0Length, int Unknown1, int Unknown2, int Unknown3, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildMemberListRequest>
{
    public static GuildMemberListRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
            unknown3 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildMemberListRequest(string0Length, unknown1, unknown2, unknown3, reader.Remaining, totalLength, true);
        }

        return new GuildMemberListRequest(string0Length, unknown1, unknown2, unknown3, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildMemberListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildMemberListRequest>
{
    public void Handle(ClientSession session, GuildMemberListRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildMemberList", 333, "按公会名与偏移分页请求成员列表",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 334 GuildBoardListReq：公会留言板分页请求留言列表（组包 0x604a05）。
// payload 前缀 E4 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E2为页/偏移系推断。
public sealed record GuildBoardListRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildBoardListRequest>
{
    public static GuildBoardListRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildBoardListRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildBoardListRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildBoardListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildBoardListRequest>
{
    public void Handle(ClientSession session, GuildBoardListRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildBoardList", 334, "公会留言板分页请求留言列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 335 GuildBoardNoticeReq：公会留言板/公告多路复用(写/删留言、写/删/改公告)（组包 0x6051ab/0x6053ad/0x607aa1/0x607c9f）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：动作后变长字段(Str/E4组合),审计只解前缀;动作对应未完全钉死。
public sealed record GuildBoardNoticeRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildBoardNoticeRequest>
{
    public static GuildBoardNoticeRequest Parse(ref PacketReader reader)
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
            return new GuildBoardNoticeRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildBoardNoticeRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildBoardNoticeHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildBoardNoticeRequest>
{
    public void Handle(ClientSession session, GuildBoardNoticeRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildBoardNotice", 335, "公会留言板/公告多路复用(写/删留言、写/删/改公告)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 336 GuildMemberManageReq：公会成员管理多路复用(申请名单/踢人/转让/权限)（组包 0x601356/0x601437/0x60318f）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：动作后变长字段,审计只解前缀;动作对应未钉死。
public sealed record GuildMemberManageRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildMemberManageRequest>
{
    public static GuildMemberManageRequest Parse(ref PacketReader reader)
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
            return new GuildMemberManageRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildMemberManageRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildMemberManageHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildMemberManageRequest>
{
    public void Handle(ClientSession session, GuildMemberManageRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildMemberManage", 336, "公会成员管理多路复用(申请名单/踢人/转让/权限)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 337 GuildJoinReq：确认后申请加入公会(公会名+ID)（组包 0x6076ff/0x610d76）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：无。
public sealed record GuildJoinRequest(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildJoinRequest>
{
    public static GuildJoinRequest Parse(ref PacketReader reader)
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
            return new GuildJoinRequest(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildJoinRequest(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildJoinHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildJoinRequest>
{
    public void Handle(ClientSession session, GuildJoinRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildJoin", 337, "确认后申请加入公会(公会名+ID)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 338 GuildQuitReq：确认后退出公会(公会名+ID)（组包 0x608e46）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：无。
public sealed record GuildQuitRequest(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildQuitRequest>
{
    public static GuildQuitRequest Parse(ref PacketReader reader)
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
            return new GuildQuitRequest(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildQuitRequest(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildQuitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildQuitRequest>
{
    public void Handle(ClientSession session, GuildQuitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildQuit", 338, "确认后退出公会(公会名+ID)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 339 GuildCreateReq：校验后确认创建新公会（组包 0x5fca0e）。
// payload 前缀 S S S S S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：五Str顺序(含公会密码,敏感只记长度)与E4含义未钉死。
public sealed record GuildCreateRequest(int String0Length, int String1Length, int String2Length, int String3Length, int String4Length, int Unknown5, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildCreateRequest>
{
    public static GuildCreateRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        var string2Length = -1;
        var string3Length = -1;
        var string4Length = -1;
        var unknown5 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
            string3Length = AuditParse.StringLengthOrNeg(ref reader);
            string4Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown5 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildCreateRequest(string0Length, string1Length, string2Length, string3Length, string4Length, unknown5, reader.Remaining, totalLength, true);
        }

        return new GuildCreateRequest(string0Length, string1Length, string2Length, string3Length, string4Length, unknown5, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildCreateHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildCreateRequest>
{
    public void Handle(ClientSession session, GuildCreateRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildCreate", 339, "校验后确认创建新公会",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} s2Len={request.String2Length} s3Len={request.String3Length} s4Len={request.String4Length} f5={request.Unknown5} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 340 GuildMemberSearchReq：按关键词搜索公会成员（组包 0x5f9028/0x5f91bb）。
// payload 前缀 S S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：两Str顺序系推断。
public sealed record GuildMemberSearchRequest(int String0Length, int String1Length, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildMemberSearchRequest>
{
    public static GuildMemberSearchRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        var unknown2 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildMemberSearchRequest(string0Length, string1Length, unknown2, reader.Remaining, totalLength, true);
        }

        return new GuildMemberSearchRequest(string0Length, string1Length, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildMemberSearchHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildMemberSearchRequest>
{
    public void Handle(ClientSession session, GuildMemberSearchRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildMemberSearch", 340, "按关键词搜索公会成员",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 341 GuildSearchReq：按关键词搜索公会（组包 0x608d34）。
// payload 前缀 E4 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E4含义未钉死。
public sealed record GuildSearchRequest(int Unknown0, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildSearchRequest>
{
    public static GuildSearchRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var string1Length = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildSearchRequest(unknown0, string1Length, reader.Remaining, totalLength, true);
        }

        return new GuildSearchRequest(unknown0, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildSearchHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildSearchRequest>
{
    public void Handle(ClientSession session, GuildSearchRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildSearch", 341, "按关键词搜索公会",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 342 GuildMemberListPageReq：我的信息公会成员列表分页(每页10)（组包 0x6001f2/0x608b3c/0x6090e7）。
// payload 前缀 E4 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：与op333/343分工系界面推断。
public sealed record GuildMemberListPageRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildMemberListPageRequest>
{
    public static GuildMemberListPageRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildMemberListPageRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new GuildMemberListPageRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildMemberListPageHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildMemberListPageRequest>
{
    public void Handle(ClientSession session, GuildMemberListPageRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildMemberListPage", 342, "我的信息公会成员列表分页(每页10)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 343 GuildControlMemberListReq：公会管理成员列表分页(每页12)（组包 0x5fe5a0/0x6001f2/0x60151b）。
// payload 前缀 E4 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：与op333/342分工系界面推断。
public sealed record GuildControlMemberListRequest(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildControlMemberListRequest>
{
    public static GuildControlMemberListRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildControlMemberListRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new GuildControlMemberListRequest(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildControlMemberListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildControlMemberListRequest>
{
    public void Handle(ClientSession session, GuildControlMemberListRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildControlMemberList", 343, "公会管理成员列表分页(每页12)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 344 GuildJoinApplicantListReq：公会管理加入审核页按偏移请求申请者列表（组包 0x5ffd12/0x6001f2/0x600e50）。
// payload 前缀 S E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：Str/E4字段为推断,偏移单位未钉死。
public sealed record GuildJoinApplicantListRequest(int String0Length, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildJoinApplicantListRequest>
{
    public static GuildJoinApplicantListRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildJoinApplicantListRequest(string0Length, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new GuildJoinApplicantListRequest(string0Length, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildJoinApplicantListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildJoinApplicantListRequest>
{
    public void Handle(ClientSession session, GuildJoinApplicantListRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildJoinApplicantList", 344, "公会管理加入审核页按偏移请求申请者列表",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 345 GuildInfoDetailReq：打开/刷新我的公会信息页请求详情（组包 0x60b2ff/0x60b547）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：Str/E4确切字段未钉死。
public sealed record GuildInfoDetailRequest(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInfoDetailRequest>
{
    public static GuildInfoDetailRequest Parse(ref PacketReader reader)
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
            return new GuildInfoDetailRequest(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildInfoDetailRequest(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInfoDetailHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInfoDetailRequest>
{
    public void Handle(ClientSession session, GuildInfoDetailRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInfoDetail", 345, "打开/刷新我的公会信息页请求详情",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 346 GuildNameCheckReq：创建公会对话框校验公会名（组包 0x5fbc4c）。
// payload 前缀 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：首Str来源未钉死。
public sealed record GuildNameCheckRequest(int String0Length, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildNameCheckRequest>
{
    public static GuildNameCheckRequest Parse(ref PacketReader reader)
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
            return new GuildNameCheckRequest(string0Length, string1Length, reader.Remaining, totalLength, true);
        }

        return new GuildNameCheckRequest(string0Length, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildNameCheckHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildNameCheckRequest>
{
    public void Handle(ClientSession session, GuildNameCheckRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildNameCheck", 346, "创建公会对话框校验公会名",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 347 GuildMemberInfoReq：公会信息页/创建成功后请求成员/详情数据（组包 0x60650b/0x6103c6/0x6110e1）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与op345分工未钉死。
public sealed record GuildMemberInfoRequest(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildMemberInfoRequest>
{
    public static GuildMemberInfoRequest Parse(ref PacketReader reader)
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
            return new GuildMemberInfoRequest(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildMemberInfoRequest(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildMemberInfoHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildMemberInfoRequest>
{
    public void Handle(ClientSession session, GuildMemberInfoRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildMemberInfo", 347, "公会信息页/创建成功后请求成员/详情数据",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 349 GuildInfoChangeReq：提交公会信息修改表单（组包 0x5ff846）。
// payload 前缀 E4 E1 S E4 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E1公开标志、Str顺序(密码敏感/介绍)未完全钉死。
public sealed record GuildInfoChangeRequest(int Unknown0, int Unknown1, int String2Length, int Unknown3, int String4Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInfoChangeRequest>
{
    public static GuildInfoChangeRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var string2Length = -1;
        var unknown3 = -1;
        var string4Length = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown3 = AuditParse.Int32OrNeg(ref reader);
            string4Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildInfoChangeRequest(unknown0, unknown1, string2Length, unknown3, string4Length, reader.Remaining, totalLength, true);
        }

        return new GuildInfoChangeRequest(unknown0, unknown1, string2Length, unknown3, string4Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInfoChangeHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInfoChangeRequest>
{
    public void Handle(ClientSession session, GuildInfoChangeRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInfoChange", 349, "提交公会信息修改表单",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} s2Len={request.String2Length} f3={request.Unknown3} s4Len={request.String4Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 350 GuildJoinWaitStatusReq：入会等待页查询加入申请等待状态（组包 0x6103c6）。
// payload 前缀 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：次Str疑本人名未钉死。
public sealed record GuildJoinWaitStatusRequest(int String0Length, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildJoinWaitStatusRequest>
{
    public static GuildJoinWaitStatusRequest Parse(ref PacketReader reader)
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
            return new GuildJoinWaitStatusRequest(string0Length, string1Length, reader.Remaining, totalLength, true);
        }

        return new GuildJoinWaitStatusRequest(string0Length, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildJoinWaitStatusHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildJoinWaitStatusRequest>
{
    public void Handle(ClientSession session, GuildJoinWaitStatusRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildJoinWaitStatus", 350, "入会等待页查询加入申请等待状态",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 351 GuildInviteReq：确认后邀请指定用户加入公会（组包 0x6100d6）。
// payload 前缀 S S E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：两E4确切含义未钉死。
public sealed record GuildInviteRequest(int String0Length, int String1Length, int Unknown2, int Unknown3, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInviteRequest>
{
    public static GuildInviteRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
            unknown3 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildInviteRequest(string0Length, string1Length, unknown2, unknown3, reader.Remaining, totalLength, true);
        }

        return new GuildInviteRequest(string0Length, string1Length, unknown2, unknown3, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInviteHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInviteRequest>
{
    public void Handle(ClientSession session, GuildInviteRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInvite", 351, "确认后邀请指定用户加入公会",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} f2={request.Unknown2} f3={request.Unknown3} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 352 GuildJoinWaitCancelReq：确认后取消公会加入等待申请（组包 0x60e8bf）。
// payload 前缀 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：Str=公会名为推断。
public sealed record GuildJoinWaitCancelRequest(int String0Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildJoinWaitCancelRequest>
{
    public static GuildJoinWaitCancelRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildJoinWaitCancelRequest(string0Length, reader.Remaining, totalLength, true);
        }

        return new GuildJoinWaitCancelRequest(string0Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildJoinWaitCancelHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildJoinWaitCancelRequest>
{
    public void Handle(ClientSession session, GuildJoinWaitCancelRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildJoinWaitCancel", 352, "确认后取消公会加入等待申请",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 353 GuildJoinApplicantCountReq：加入审核页打开先请求申请者计数/概况（组包 0x6001f2/0x600e50）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：响应内容未查,E4=公会ID为推断。
public sealed record GuildJoinApplicantCountRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildJoinApplicantCountRequest>
{
    public static GuildJoinApplicantCountRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildJoinApplicantCountRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new GuildJoinApplicantCountRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildJoinApplicantCountHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildJoinApplicantCountRequest>
{
    public void Handle(ClientSession session, GuildJoinApplicantCountRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildJoinApplicantCount", 353, "加入审核页打开先请求申请者计数/概况",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 354 GuildInviteReplyReq：回复公会邀请(E1=1接受/0拒绝)（组包 0x4fee7f）。
// payload 前缀 E1 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：两Str顺序未钉死。
public sealed record GuildInviteReplyRequest(int Unknown0, int String1Length, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInviteReplyRequest>
{
    public static GuildInviteReplyRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var string1Length = -1;
        var string2Length = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildInviteReplyRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, true);
        }

        return new GuildInviteReplyRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInviteReplyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInviteReplyRequest>
{
    public void Handle(ClientSession session, GuildInviteReplyRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInviteReply", 354, "回复公会邀请(E1=1接受/0拒绝)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 393 GuildInfoRefreshReq：公会状态变更后刷新上报（组包 0x4fddb8等7处）。
// payload 前缀 E4 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E4是否公会ID、E1状态码全集、独立通道未钉死。
public sealed record GuildInfoRefreshRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildInfoRefreshRequest>
{
    public static GuildInfoRefreshRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildInfoRefreshRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new GuildInfoRefreshRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildInfoRefreshHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildInfoRefreshRequest>
{
    public void Handle(ClientSession session, GuildInfoRefreshRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildInfoRefresh", 393, "公会状态变更后刷新上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
