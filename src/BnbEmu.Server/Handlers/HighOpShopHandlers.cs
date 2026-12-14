using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：商城/物品/篮子段 op 266-314，共 20 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 266 ToggleStateReq：开关类请求(0/1)（组包 0x50567c/0x5cdc06/0x6634c7）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：开关对象未钉死,疑物品相关;68d9fa发送疑带等待未证实。
public sealed record ToggleStateRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ToggleStateRequest>
{
    public static ToggleStateRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ToggleStateRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new ToggleStateRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class ToggleStateHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ToggleStateRequest>
{
    public void Handle(ClientSession session, ToggleStateRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ToggleState", 266, "开关类请求(0/1)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 268 UnknownOp268Req：两道校验后上报单个四字节值（组包 0x663403）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E4语义疑物品唯一ID未钉死;68d9fa疑带等待未证实。
public sealed record UnknownOp268Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp268Request>
{
    public static UnknownOp268Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp268Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp268Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp268Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp268Request>
{
    public void Handle(ClientSession session, UnknownOp268Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp268", 268, "两道校验后上报单个四字节值",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 269 DeleteItemReq：确认删除物品请求（组包 0x6543ac）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：后随条件敏感串(疑物品锁/二级密码)及尾E4,审计只解前缀;68d9fa疑带等待未证实。
public sealed record DeleteItemRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DeleteItemRequest>
{
    public static DeleteItemRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new DeleteItemRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new DeleteItemRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class DeleteItemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DeleteItemRequest>
{
    public void Handle(ClientSession session, DeleteItemRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DeleteItem", 269, "确认删除物品请求",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 270 UnknownOp270Req：对指定物品执行某操作疑使用/装备（组包 0x653cc2）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：操作语义未钉死;68d9fa疑带等待未证实。
public sealed record UnknownOp270Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp270Request>
{
    public static UnknownOp270Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp270Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp270Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp270Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp270Request>
{
    public void Handle(ClientSession session, UnknownOp270Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp270", 270, "对指定物品执行某操作疑使用/装备",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 271 UnknownOp271Req：分两组上报四字节值对列表（组包 0x6765c8）。
// payload 前缀 E1 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：值对语义与分组含义未钉死,审计只解前缀。
public sealed record UnknownOp271Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp271Request>
{
    public static UnknownOp271Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp271Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp271Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp271Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp271Request>
{
    public void Handle(ClientSession session, UnknownOp271Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp271", 271, "分两组上报四字节值对列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 275 UnknownOp275Req：上报24槽数组有效条目(id,字符串)列表（组包 0x4c1893）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：首E1、条目类型与字符串含义未钉死,审计只解前缀。
public sealed record UnknownOp275Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp275Request>
{
    public static UnknownOp275Request Parse(ref PacketReader reader)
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
            return new UnknownOp275Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp275Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp275Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp275Request>
{
    public void Handle(ClientSession session, UnknownOp275Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp275", 275, "上报24槽数组有效条目(id,字符串)列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 279 PresentItemReq：赠送商品给他人（组包 0x5c2312/0x66b4ed/0x6a85a4）。
// payload 前缀 E4 S S S E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：第三串疑物品锁密码(敏感,条件追加)、尾E1及68d9fa尾部未钉死。
public sealed record PresentItemRequest(int Unknown0, int String1Length, int String2Length, int String3Length, int Unknown4, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<PresentItemRequest>
{
    public static PresentItemRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var string1Length = -1;
        var string2Length = -1;
        var string3Length = -1;
        var unknown4 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
            string3Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown4 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new PresentItemRequest(unknown0, string1Length, string2Length, string3Length, unknown4, reader.Remaining, totalLength, true);
        }

        return new PresentItemRequest(unknown0, string1Length, string2Length, string3Length, unknown4, reader.Remaining, totalLength, false);
    }
}

public sealed class PresentItemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<PresentItemRequest>
{
    public void Handle(ClientSession session, PresentItemRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "PresentItem", 279, "赠送商品给他人(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} s2Len={request.String2Length} s3Len={request.String3Length} f4={request.Unknown4} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 280 CouponRedeemReq：兑换/赠送优惠券（组包 0x4c470e/0x4c8037）。
// payload 前缀 S S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：券码(敏感)拼接格式、68d9fa尾部未钉死。
public sealed record CouponRedeemRequest(int String0Length, int String1Length, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CouponRedeemRequest>
{
    public static CouponRedeemRequest Parse(ref PacketReader reader)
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
            return new CouponRedeemRequest(string0Length, string1Length, string2Length, reader.Remaining, totalLength, true);
        }

        return new CouponRedeemRequest(string0Length, string1Length, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class CouponRedeemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CouponRedeemRequest>
{
    public void Handle(ClientSession session, CouponRedeemRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CouponRedeem", 280, "兑换/赠送优惠券(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 282 ExtendItemPeriodReq：限时物品续期/修理（组包 0x6676e5）。
// payload 前缀 E4 E4 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：第二E4含义、续期还是修理、条件密码串(敏感)未钉死。
public sealed record ExtendItemPeriodRequest(int Unknown0, int Unknown1, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ExtendItemPeriodRequest>
{
    public static ExtendItemPeriodRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var string2Length = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            string2Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ExtendItemPeriodRequest(unknown0, unknown1, string2Length, reader.Remaining, totalLength, true);
        }

        return new ExtendItemPeriodRequest(unknown0, unknown1, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class ExtendItemPeriodHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ExtendItemPeriodRequest>
{
    public void Handle(ClientSession session, ExtendItemPeriodRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ExtendItemPeriod", 282, "限时物品续期/修理",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 283 NexonIdBindReq：NexonClub对话框提交ID/密码绑定（组包 0x4fe671）。
// payload 前缀 E1 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E1枚举、与op30分工未钉死;密码串敏感(cipher变体疑)。
public sealed record NexonIdBindRequest(int Unknown0, int String1Length, int String2Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<NexonIdBindRequest>
{
    public static NexonIdBindRequest Parse(ref PacketReader reader)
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
            return new NexonIdBindRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, true);
        }

        return new NexonIdBindRequest(unknown0, string1Length, string2Length, reader.Remaining, totalLength, false);
    }
}

public sealed class NexonIdBindHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<NexonIdBindRequest>
{
    public void Handle(ClientSession session, NexonIdBindRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "NexonIdBind", 283, "NexonClub对话框提交ID/密码绑定",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} s1Len={request.String1Length} s2Len={request.String2Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 284 StopRollingAniReq：点击停止动画按钮请求停转（组包 0x697823）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：所属玩法(扭蛋/篮子)、68d9fa尾部未钉死。
public sealed record StopRollingAniRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<StopRollingAniRequest>
{
    public static StopRollingAniRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new StopRollingAniRequest(reader.Remaining, totalLength, true);
        }

        return new StopRollingAniRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class StopRollingAniHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<StopRollingAniRequest>
{
    public void Handle(ClientSession session, StopRollingAniRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "StopRollingAni", 284, "点击停止动画按钮请求停转",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 285 UnknownOp285Req：点击4槽列表物品确认后发送,疑领取槽位物品（组包 0x696575）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：语义、68d9fa尾部未钉死。
public sealed record UnknownOp285Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp285Request>
{
    public static UnknownOp285Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp285Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp285Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp285Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp285Request>
{
    public void Handle(ClientSession session, UnknownOp285Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp285", 285, "点击4槽列表物品确认后发送,疑领取槽位物品",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 306 GachaponRollReq：使用扭蛋券抽卡（组包 0x6a563b）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：E4是券id还是机器id、68d9fa尾部未钉死。
public sealed record GachaponRollRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GachaponRollRequest>
{
    public static GachaponRollRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GachaponRollRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new GachaponRollRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class GachaponRollHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GachaponRollRequest>
{
    public void Handle(ClientSession session, GachaponRollRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GachaponRoll", 306, "使用扭蛋券抽卡(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 307 BasketDlgCloseReq：关闭敲蛋篮子对话框通知（组包 0x6a02c5/0x6a47a4）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：无。未钉死点：68d9fa尾部未钉死。
public sealed record BasketDlgCloseRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BasketDlgCloseRequest>
{
    public static BasketDlgCloseRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new BasketDlgCloseRequest(reader.Remaining, totalLength, true);
        }

        return new BasketDlgCloseRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class BasketDlgCloseHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BasketDlgCloseRequest>
{
    public void Handle(ClientSession session, BasketDlgCloseRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BasketDlgClose", 307, "关闭敲蛋篮子对话框通知",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 308 BuyGuildItemReq：购买#类商品(疑建公会道具)（组包 0x669d26）。
// payload 前缀 S E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：Str疑公会名(+0x34变体,cipher未钉死)、68d9fa尾部未钉死。
public sealed record BuyGuildItemRequest(int String0Length, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BuyGuildItemRequest>
{
    public static BuyGuildItemRequest Parse(ref PacketReader reader)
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
            return new BuyGuildItemRequest(string0Length, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new BuyGuildItemRequest(string0Length, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class BuyGuildItemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BuyGuildItemRequest>
{
    public void Handle(ClientSession session, BuyGuildItemRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BuyGuildItem", 308, "购买#类商品(疑建公会道具)(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 309 ShopApplyHashItemReq：商城应用#类物品效果后上报（组包 0x66a017）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：#类物品类别未钉死。
public sealed record ShopApplyHashItemRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ShopApplyHashItemRequest>
{
    public static ShopApplyHashItemRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ShopApplyHashItemRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new ShopApplyHashItemRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class ShopApplyHashItemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ShopApplyHashItemRequest>
{
    public void Handle(ClientSession session, ShopApplyHashItemRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ShopApplyHashItem", 309, "商城应用#类物品效果后上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 311 BasketBreakEggReq：篮子敲蛋（组包 0x6a3722）。
// payload 前缀 E1 E4 E4 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：中间3个E4含义、68d9fa尾部未钉死。
public sealed record BasketBreakEggRequest(int Unknown0, int Unknown1, int Unknown2, int Unknown3, int Unknown4, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BasketBreakEggRequest>
{
    public static BasketBreakEggRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        var unknown4 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
            unknown3 = AuditParse.Int32OrNeg(ref reader);
            unknown4 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BasketBreakEggRequest(unknown0, unknown1, unknown2, unknown3, unknown4, reader.Remaining, totalLength, true);
        }

        return new BasketBreakEggRequest(unknown0, unknown1, unknown2, unknown3, unknown4, reader.Remaining, totalLength, false);
    }
}

public sealed class BasketBreakEggHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BasketBreakEggRequest>
{
    public void Handle(ClientSession session, BasketBreakEggRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BasketBreakEgg", 311, "篮子敲蛋(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} f4={request.Unknown4} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 312 BasketInfoReq：打开篮子对话框请求篮子信息（组包 0x6a2653）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与op313分工、68d9fa尾部未钉死。
public sealed record BasketInfoRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BasketInfoRequest>
{
    public static BasketInfoRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new BasketInfoRequest(reader.Remaining, totalLength, true);
        }

        return new BasketInfoRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class BasketInfoHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BasketInfoRequest>
{
    public void Handle(ClientSession session, BasketInfoRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BasketInfo", 312, "打开篮子对话框请求篮子信息",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 313 BasketListReq：打开篮子对话框请求篮子物品列表（组包 0x6a2653）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与op312分工、68d9fa尾部未钉死。
public sealed record BasketListRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BasketListRequest>
{
    public static BasketListRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BasketListRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new BasketListRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class BasketListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BasketListRequest>
{
    public void Handle(ClientSession session, BasketListRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BasketList", 313, "打开篮子对话框请求篮子物品列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 314 BasketEggFullReq：篮子蛋数合计5时疑篮子满/蛋处理请求（组包 0x6a0266）。
// payload 前缀 E4 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：字段含义、确切动作未钉死;可能连带op321。
public sealed record BasketEggFullRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BasketEggFullRequest>
{
    public static BasketEggFullRequest Parse(ref PacketReader reader)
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
            return new BasketEggFullRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new BasketEggFullRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class BasketEggFullHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BasketEggFullRequest>
{
    public void Handle(ClientSession session, BasketEggFullRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BasketEggFull", 314, "篮子蛋数合计5时疑篮子满/蛋处理请求",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
