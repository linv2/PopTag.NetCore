using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：情侣/短信/MyPage段 op 287-305，共 12 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 287 FxItemListSyncReq：上传特效物品列表同步(后随数量×条目)（组包 0x5cf743）。
// payload 前缀 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：每项8×E4 E1 E1 Str Str字段含义未钉死;审计只解前缀。
public sealed record FxItemListSyncRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<FxItemListSyncRequest>
{
    public static FxItemListSyncRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new FxItemListSyncRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new FxItemListSyncRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class FxItemListSyncHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<FxItemListSyncRequest>
{
    public void Handle(ClientSession session, FxItemListSyncRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "FxItemListSync", 287, "上传特效物品列表同步(后随数量×条目)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 289 CoupleInfoReq：MyPage页签按名字查情侣/伙伴信息（组包 0x5d71b6）。
// payload 前缀 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：页签身份未钉死。
public sealed record CoupleInfoRequest(int String0Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CoupleInfoRequest>
{
    public static CoupleInfoRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new CoupleInfoRequest(string0Length, reader.Remaining, totalLength, true);
        }

        return new CoupleInfoRequest(string0Length, reader.Remaining, totalLength, false);
    }
}

public sealed class CoupleInfoHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CoupleInfoRequest>
{
    public void Handle(ClientSession session, CoupleInfoRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CoupleInfo", 289, "MyPage页签按名字查情侣/伙伴信息",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 291 ModifyInfoExtraReq：op65 后条件补发情侣共同留言 B（组包 0x5E2F44）。
// payload E1(主人索引) Str(宣言B明文串)。客户端仅当 edit B 文本与名片结构体
// +0x1F0 原值不同才发；服务端不回填时 edit B 恒为 18 字默认文案、每次修改都重发
// （队长实测三次均带 op291）。落库并在 op73 名片回填同一文本后不再重发。
public sealed record ModifyInfoExtraRequest(int OwnerIndex, string CoupleMessage, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ModifyInfoExtraRequest>
{
    public static ModifyInfoExtraRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var ownerIndex = -1;
        var coupleMessage = "";
        try
        {
            ownerIndex = AuditParse.ByteOrNeg(ref reader);
            coupleMessage = AuditParse.StringOrEmpty(ref reader);
        }
        catch (ProtocolException)
        {
            return new ModifyInfoExtraRequest(ownerIndex, coupleMessage, reader.Remaining, totalLength, true);
        }

        return new ModifyInfoExtraRequest(ownerIndex, coupleMessage, reader.Remaining, totalLength, false);
    }
}

public sealed class ModifyInfoExtraHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ModifyInfoExtraRequest>
{
    public void Handle(ClientSession session, ModifyInfoExtraRequest request)
    {
        var saved = !request.ParseFailed &&
                    session.PlayerId is { } playerId &&
                    game.Players.UpdateCoupleMessage(playerId, request.CoupleMessage);
        AuditLog.Log(
            logger, "ModifyInfoExtra", 291, "情侣共同留言B",
            request.ParseFailed
                ? "payload解析失败"
                : $"f0={request.OwnerIndex} 宣言B长={request.CoupleMessage.Length} rest={request.RestLength} 保存={saved}",
            request.TotalLength, session);
    }
}

// op 292 CoupleInfoReq2：同op289批次追加的第二查询（组包 0x5d71b6）。
// payload 前缀 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与op289分工未钉死。
public sealed record CoupleInfoRequest2(int String0Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CoupleInfoRequest2>
{
    public static CoupleInfoRequest2 Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new CoupleInfoRequest2(string0Length, reader.Remaining, totalLength, true);
        }

        return new CoupleInfoRequest2(string0Length, reader.Remaining, totalLength, false);
    }
}

public sealed class CoupleInfoHandler2(GameContext game, ILogger? logger = null)
    : IPacketHandler<CoupleInfoRequest2>
{
    public void Handle(ClientSession session, CoupleInfoRequest2 request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CoupleInfoReq2", 292, "同op289批次追加的第二查询",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 295 UnknownOp295Req：进频道初始化条件发送(配置0x15且角色类型7-10)（组包 0x4e02ac）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：语义未钉死。
public sealed record UnknownOp295Request(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp295Request>
{
    public static UnknownOp295Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new UnknownOp295Request(reader.Remaining, totalLength, true);
        }

        return new UnknownOp295Request(reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp295Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp295Request>
{
    public void Handle(ClientSession session, UnknownOp295Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp295", 295, "进频道初始化条件发送(配置0x15且角色类型7-10)",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 296 SendSmsReq：发送站内短信/留言（组包 0x4b18a5）。
// payload 前缀 S S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：无。未钉死点：第一串身份未钉死;正文敏感只记长度。
public sealed record SendSmsRequest(int String0Length, int String1Length, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SendSmsRequest>
{
    public static SendSmsRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        var string2Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SendSmsRequest(string0Length, string1Length, string2Length, reader.Remaining, totalLength, true);
        }

        return new SendSmsRequest(string0Length, string1Length, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class SendSmsHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SendSmsRequest>
{
    public void Handle(ClientSession session, SendSmsRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SendSms", 296, "发送站内短信/留言",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 298 DeleteSmsReq：删除选中的一条站内留言（组包 0x4b056a）。
// payload 前缀 S E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：Str身份未钉死。
public sealed record DeleteSmsRequest(int String0Length, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DeleteSmsRequest>
{
    public static DeleteSmsRequest Parse(ref PacketReader reader)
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
            return new DeleteSmsRequest(string0Length, unknown1, reader.Remaining, totalLength, true);
        }

        return new DeleteSmsRequest(string0Length, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class DeleteSmsHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DeleteSmsRequest>
{
    public void Handle(ClientSession session, DeleteSmsRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DeleteSms", 298, "删除选中的一条站内留言",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 299 DeleteAllSmsReq：删除全部站内留言（组包 0x4afd84）。
// payload 前缀 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：Str身份未钉死。
public sealed record DeleteAllSmsRequest(int String0Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DeleteAllSmsRequest>
{
    public static DeleteAllSmsRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new DeleteAllSmsRequest(string0Length, reader.Remaining, totalLength, true);
        }

        return new DeleteAllSmsRequest(string0Length, reader.Remaining, totalLength, false);
    }
}

public sealed class DeleteAllSmsHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DeleteAllSmsRequest>
{
    public void Handle(ClientSession session, DeleteAllSmsRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DeleteAllSms", 299, "删除全部站内留言",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 300 UnknownOp300Req：进频道初始化条件发送(配置0x15且槽位类型7-10)（组包 0x51233e）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：语义未钉死。
public sealed record UnknownOp300Request(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp300Request>
{
    public static UnknownOp300Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new UnknownOp300Request(reader.Remaining, totalLength, true);
        }

        return new UnknownOp300Request(reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp300Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp300Request>
{
    public void Handle(ClientSession session, UnknownOp300Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp300", 300, "进频道初始化条件发送(配置0x15且槽位类型7-10)",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 303 CoupleProposeReq：对话框提交疑情侣求婚/好友申请（组包 0x69a57b）。
// payload 前缀 E1 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：无。未钉死点：情侣还是好友、第三串含义未钉死。
public sealed record CoupleProposeRequest(int Unknown0, int String1Length, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CoupleProposeRequest>
{
    public static CoupleProposeRequest Parse(ref PacketReader reader)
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
            return new CoupleProposeRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, true);
        }

        return new CoupleProposeRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class CoupleProposeHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CoupleProposeRequest>
{
    public void Handle(ClientSession session, CoupleProposeRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CouplePropose", 303, "对话框提交疑情侣求婚/好友申请",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 304 CoupleInviteReplyReq：回应情侣/好友邀请（组包 0x69a298）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：邀请类型与标志取值未钉死。
public sealed record CoupleInviteReplyRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CoupleInviteReplyRequest>
{
    public static CoupleInviteReplyRequest Parse(ref PacketReader reader)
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
            return new CoupleInviteReplyRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new CoupleInviteReplyRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class CoupleInviteReplyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CoupleInviteReplyRequest>
{
    public void Handle(ClientSession session, CoupleInviteReplyRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CoupleInviteReply", 304, "回应情侣/好友邀请",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 305 LeaveCoupleReq：解除情侣关系（组包 0x69aba1）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：E1是玩家索引还是槽位未钉死。
public sealed record LeaveCoupleRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<LeaveCoupleRequest>
{
    public static LeaveCoupleRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new LeaveCoupleRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new LeaveCoupleRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class LeaveCoupleHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<LeaveCoupleRequest>
{
    public void Handle(ClientSession session, LeaveCoupleRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "LeaveCouple", 305, "解除情侣关系",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
