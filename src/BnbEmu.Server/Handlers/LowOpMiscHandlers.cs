using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a1 低段补齐：杂项段 op 43/45/54/71/79/91/94/98/99/100/104/113/120/122/123/128/129/130。
// 背景与分档见 LowOpLoginHandlers.kt 文件头。敏感串只记长度。

// op 43 QuestAcceptReq：点击任务条目按钮，疑接受/开始任务（组包 0x5f1dbe）。
// payload E1(任务分类) E4(条目计数) E4(按钮索引 0-19)。
// 任务相关已证实，“接受”动作是推测。
public sealed record QuestAcceptRequest(int Category, int Count, int Index, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<QuestAcceptRequest>
{
    public static QuestAcceptRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var category = -1;
        var count = -1;
        var index = -1;
        try
        {
            category = AuditParse.ByteOrNeg(ref reader);
            count = AuditParse.Int32OrNeg(ref reader);
            index = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new QuestAcceptRequest(category, count, index, reader.Remaining, totalLength, true);
        }

        return new QuestAcceptRequest(category, count, index, reader.Remaining, totalLength, false);
    }
}

public sealed class QuestAcceptHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<QuestAcceptRequest>
{
    public void Handle(ClientSession session, QuestAcceptRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "QuestAccept", 43, "任务条目按钮",
            request.ParseFailed ? "payload解析失败" : $"category={request.Category} count={request.Count} index={request.Index}",
            request.TotalLength, session);
    }
}

// op 45 UnknownOp45Req：payload E1 E4 E4（组包 0x5ea79f，与 op 43 同形），
// 无任何调用者，疑似死代码，语义未知。
public sealed record UnknownOp45Request(int UnknownB, int UnknownValue1, int UnknownValue2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp45Request>
{
    public static UnknownOp45Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknownB = -1;
        var unknownValue1 = -1;
        var unknownValue2 = -1;
        try
        {
            unknownB = AuditParse.ByteOrNeg(ref reader);
            unknownValue1 = AuditParse.Int32OrNeg(ref reader);
            unknownValue2 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp45Request(unknownB, unknownValue1, unknownValue2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp45Request(unknownB, unknownValue1, unknownValue2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp45Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp45Request>
{
    public void Handle(ClientSession session, UnknownOp45Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp45", 45, "疑死代码(语义未知)",
            request.ParseFailed ? "payload解析失败" : $"b={request.UnknownB} v1={request.UnknownValue1} v2={request.UnknownValue2}",
            request.TotalLength, session);
    }
}

// op 54 UnknownOp54Req：疑 8 槽数值状态增量上报（组包 0x403869，库代码区）。
// payload E1(0) E1(count) + count×(u8 索引 + u16 LE 原始值，原始字节块)。
// Buffer 是否带长度前缀未钉死，只记原始字节数。语义未知。
public sealed record UnknownOp54Request(int Zero, int Count, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp54Request>
{
    public static UnknownOp54Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var zero = -1;
        var count = -1;
        try
        {
            zero = AuditParse.ByteOrNeg(ref reader);
            count = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp54Request(zero, count, reader.Remaining, totalLength, true);
        }

        return new UnknownOp54Request(zero, count, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp54Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp54Request>
{
    public void Handle(ClientSession session, UnknownOp54Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp54", 54, "数值状态增量(语义未知)",
            request.ParseFailed ? "payload解析失败" : $"zero={request.Zero} count={request.Count} rawBytes={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 71 SelectUserReq：同频道内切换当前角色/用户（组包 0x626c49）。
// payload E1(选中索引)。双角色账号才弹选择框。置信度高。
public sealed record SelectUserRequest(int Index, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SelectUserRequest>
{
    public static SelectUserRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var index = -1;
        try
        {
            index = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SelectUserRequest(index, reader.Remaining, totalLength, true);
        }

        return new SelectUserRequest(index, reader.Remaining, totalLength, false);
    }
}

public sealed class SelectUserHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SelectUserRequest>
{
    public void Handle(ClientSession session, SelectUserRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SelectUser", 71, "切换当前角色",
            request.ParseFailed ? "payload解析失败" : $"index={request.Index}",
            request.TotalLength, session);
    }
}

// op 79 AltUserListPageReq：请求另一页用户简要信息列表（组包 0x4e0273，
// 与 op 64 同构的第二列表，广场/大厅页签切换）。
// payload E2(偏移)；回应 S→C op 69：E2(偏移) E1(count) + count×UserSimpleInfo。
// ⚠ 有等待锁（this+0x22d4=1，S69 到达清零），不回应卡住翻页；
// 两列表确切区分（全体/好友/公会）未钉死，真机出现时优先补回应。置信度高。
public sealed record AltUserListPageRequest(int Offset, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<AltUserListPageRequest>
{
    public static AltUserListPageRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var offset = -1;
        try
        {
            offset = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new AltUserListPageRequest(offset, reader.Remaining, totalLength, true);
        }

        return new AltUserListPageRequest(offset, reader.Remaining, totalLength, false);
    }
}

public sealed class AltUserListPageHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<AltUserListPageRequest>
{
    public void Handle(ClientSession session, AltUserListPageRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "AltUserListPage", 79, "用户列表翻页(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"offset={request.Offset}",
            request.TotalLength, session);
    }
}

// op 91 BanVoteReq：踢人投票表态（组包 0x4f25f2/0x52752b，已证实）。
// payload E4(疑被踢者userId，S→C op 91 首字段原样回填) E1(agree 0/1)。
public sealed record BanVoteRequest(int UserId, int Agree, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BanVoteRequest>
{
    public static BanVoteRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var userId = -1;
        var agree = -1;
        try
        {
            userId = AuditParse.Int32OrNeg(ref reader);
            agree = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BanVoteRequest(userId, agree, reader.Remaining, totalLength, true);
        }

        return new BanVoteRequest(userId, agree, reader.Remaining, totalLength, false);
    }
}

public sealed class BanVoteHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BanVoteRequest>
{
    public void Handle(ClientSession session, BanVoteRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BanVote", 91, "踢人投票表态",
            request.ParseFailed ? "payload解析失败" : $"userId={request.UserId} agree={request.Agree}",
            request.TotalLength, session);
    }
}

// op 94 UnknownOp94Req：疑角色外观/装备状态同步（组包 0x4efaf9 等六处）。
// payload E1(slot) E1 E1 E2，后三字段来自防篡改混淆值，静态不可读。
// 本地先行应用，疑服务端转发给他人，转发包号未知。语义推测。
public sealed record UnknownOp94Request(int Slot, int UnknownA, int UnknownB, int UnknownValue, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp94Request>
{
    public static UnknownOp94Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var slot = -1;
        var unknownA = -1;
        var unknownB = -1;
        var unknownValue = -1;
        try
        {
            slot = AuditParse.ByteOrNeg(ref reader);
            unknownA = AuditParse.ByteOrNeg(ref reader);
            unknownB = AuditParse.ByteOrNeg(ref reader);
            unknownValue = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp94Request(slot, unknownA, unknownB, unknownValue, reader.Remaining, totalLength, true);
        }

        return new UnknownOp94Request(slot, unknownA, unknownB, unknownValue, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp94Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp94Request>
{
    public void Handle(ClientSession session, UnknownOp94Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp94", 94, "疑装备状态同步",
            request.ParseFailed ? "payload解析失败" : $"slot={request.Slot} a={request.UnknownA} b={request.UnknownB} v={request.UnknownValue}",
            request.TotalLength, session);
    }
}

// op 98 UnknownOp98Req：房间舞台包（组包 0x4f0634），语义未知。
// payload E1(index) E2(count) + count×(E4 E4 E4)，三元组内容无证据。
// op98 三元组条目，内容无证据、语义未钉死。
public sealed record UnknownOp98Triple(int Value1, int Value2, int Value3);

public sealed record UnknownOp98Request(
    int Index,
    int Count,
    IReadOnlyList<UnknownOp98Triple> Triples,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<UnknownOp98Request>
{
    public static UnknownOp98Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var index = -1;
        var count = -1;
        var triples = new List<UnknownOp98Triple>();
        try
        {
            index = AuditParse.ByteOrNeg(ref reader);
            count = AuditParse.UInt16OrNeg(ref reader);
            // 上限 16 组与原版一致，防畸形 count 撑爆审计摘要。
            for (var i = 0; i < count && i < 16 && reader.Remaining >= 12; i++)
            {
                triples.Add(new UnknownOp98Triple(
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
            }
        }
        catch (ProtocolException)
        {
            return new UnknownOp98Request(
                index, count, triples, reader.Remaining, totalLength, true);
        }

        return new UnknownOp98Request(
            index, count, triples, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp98Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp98Request>
{
    public void Handle(ClientSession session, UnknownOp98Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp98", 98, "房间舞台包(语义未知)",
            request.ParseFailed
                ? "payload解析失败"
                : $"index={request.Index} count={request.Count} triples={AuditLog.List(
                    request.Triples.Select(t => $"({t.Value1},{t.Value2},{t.Value3})"))}",
            request.TotalLength, session);
    }
}

// op 99 ExchangeActionReq：个人交易确认/取消类动作（组包 0x61201c）。
// payload E1(action，实测 2/3/5)，各值确切含义推测，回应包未知。置信度高。
public sealed record ExchangeActionRequest(int Action, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ExchangeActionRequest>
{
    public static ExchangeActionRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var action = -1;
        try
        {
            action = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ExchangeActionRequest(action, reader.Remaining, totalLength, true);
        }

        return new ExchangeActionRequest(action, reader.Remaining, totalLength, false);
    }
}

public sealed class ExchangeActionHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ExchangeActionRequest>
{
    public void Handle(ClientSession session, ExchangeActionRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ExchangeAction", 99, "交易确认/取消动作",
            request.ParseFailed ? "payload解析失败" : $"action={request.Action}",
            request.TotalLength, session);
    }
}

// op 100 ShopPresentPassCheckReq：商城赠送的 Nexon 密码校验提交
// （组包 0x612a75，已证实）。payload Str(密码)，只记长度。
public sealed record ShopPresentPassCheckRequest(int PasswordLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ShopPresentPassCheckRequest>
{
    public static ShopPresentPassCheckRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var passwordLength = -1;
        try
        {
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ShopPresentPassCheckRequest(passwordLength, reader.Remaining, totalLength, true);
        }

        return new ShopPresentPassCheckRequest(passwordLength, reader.Remaining, totalLength, false);
    }
}

public sealed class ShopPresentPassCheckHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ShopPresentPassCheckRequest>
{
    public void Handle(ClientSession session, ShopPresentPassCheckRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ShopPresentPassCheck", 100, "商城赠送密码校验",
            request.ParseFailed ? "payload解析失败" : $"pwLen={request.PasswordLength}",
            request.TotalLength, session);
    }
}

// op 104 PunishUserReq：GM 处罚/封号提交（组包 0x4a37db）。
// payload Str(目标名) E2(permission 0x3FD-0x401) E1(天数 1/3/7/30/365)
// Str(理由) Str(疑GM凭据，配置开启时才非空)。
// 第五串只记长度；理由只记长度。置信度高。
public sealed record PunishUserRequest(string Target, int Permission, int Days, int ReasonLength, int SecretLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<PunishUserRequest>
{
    public static PunishUserRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var target = "";
        var permission = -1;
        var days = -1;
        var reasonLength = -1;
        var secretLength = -1;
        try
        {
            target = AuditParse.StringOrEmpty(ref reader);
            permission = AuditParse.UInt16OrNeg(ref reader);
            days = AuditParse.ByteOrNeg(ref reader);
            reasonLength = AuditParse.StringLengthOrNeg(ref reader);
            secretLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new PunishUserRequest(target, permission, days, reasonLength, secretLength, reader.Remaining, totalLength, true);
        }

        return new PunishUserRequest(target, permission, days, reasonLength, secretLength, reader.Remaining, totalLength, false);
    }
}

public sealed class PunishUserHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<PunishUserRequest>
{
    public void Handle(ClientSession session, PunishUserRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "PunishUser", 104, "GM处罚提交",
            request.ParseFailed ? "payload解析失败" : $"target='{request.Target}' permission={request.Permission} days={request.Days} reasonLen={request.ReasonLength} secretLen={request.SecretLength}",
            request.TotalLength, session);
    }
}

// op 113 UnknownOp113Req：疑地图脚本坐标/格子列表上报（组包 0x57b39c），
// 由 S→C op 152 触发。payload E2 E2 E2(count) + count×(E1 E1)。
// 字段含义与 S152 语义未钉死。语义推测。
// op113 坐标对条目，字段含义未钉死。
public sealed record UnknownOp113Pair(int First, int Second);

public sealed record UnknownOp113Request(
    int UnknownA,
    int UnknownB,
    int Count,
    IReadOnlyList<UnknownOp113Pair> Pairs,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<UnknownOp113Request>
{
    public static UnknownOp113Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknownA = -1;
        var unknownB = -1;
        var count = -1;
        var pairs = new List<UnknownOp113Pair>();
        try
        {
            unknownA = AuditParse.UInt16OrNeg(ref reader);
            unknownB = AuditParse.UInt16OrNeg(ref reader);
            count = AuditParse.UInt16OrNeg(ref reader);
            // 上限 32 对与原版一致。
            for (var i = 0; i < count && i < 32 && reader.Remaining >= 2; i++)
            {
                pairs.Add(new UnknownOp113Pair(reader.ReadByte(), reader.ReadByte()));
            }
        }
        catch (ProtocolException)
        {
            return new UnknownOp113Request(
                unknownA, unknownB, count, pairs, reader.Remaining, totalLength, true);
        }

        return new UnknownOp113Request(
            unknownA, unknownB, count, pairs, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp113Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp113Request>
{
    public void Handle(ClientSession session, UnknownOp113Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp113", 113, "疑地图脚本格子列表",
            request.ParseFailed
                ? "payload解析失败"
                : $"a={request.UnknownA} b={request.UnknownB} count={request.Count} " +
                  $"pairs={AuditLog.List(request.Pairs.Select(p => $"({p.First},{p.Second})"))}",
            request.TotalLength, session);
    }
}

// op 120 RabbitCatchEventReq：抓兔子玩法对象事件上报（组包 0x591b39 等五处）。
// 首字段 E2 子类型 0-4，五变体（id 多为 E4、子类型 2 为 E2，坐标为格坐标）。
// 各子类型含义未知。玩法归属置信度高。
public sealed record RabbitCatchEventRequest(
    int Subtype,
    IReadOnlyList<int> RestValues,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<RabbitCatchEventRequest>
{
    public static RabbitCatchEventRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var subtype = -1;
        var restValues = new List<int>();
        try
        {
            subtype = AuditParse.UInt16OrNeg(ref reader);
            // 变体字段宽不一（E2/E4 混排），审计只按 E2 切分记录原始值序列，上限 8 个。
            while (reader.Remaining >= 2 && restValues.Count < 8)
            {
                restValues.Add(reader.ReadUInt16());
            }
        }
        catch (ProtocolException)
        {
            return new RabbitCatchEventRequest(
                subtype, restValues, reader.Remaining, totalLength, true);
        }

        return new RabbitCatchEventRequest(
            subtype, restValues, reader.Remaining, totalLength, false);
    }
}

public sealed class RabbitCatchEventHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<RabbitCatchEventRequest>
{
    public void Handle(ClientSession session, RabbitCatchEventRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "RabbitCatchEvent", 120, "抓兔子对象事件",
            request.ParseFailed
                ? "payload解析失败"
                : $"subtype={request.Subtype} restE2={AuditLog.List(request.RestValues)}",
            request.TotalLength, session);
    }
}

// op 122 UnknownOp122Req：局内舞台包（组包 0x54a9dc，与 S→C 122 无证据相关）。
// payload E1 E1 E1 E1，p1 低 4 位参与本地广播。语义未知。
public sealed record UnknownOp122Request(
    IReadOnlyList<int> Fields,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<UnknownOp122Request>
{
    public static UnknownOp122Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var fields = new List<int>();
        try
        {
            for (var i = 0; i < 4; i++)
            {
                fields.Add(AuditParse.ByteOrNeg(ref reader));
            }
        }
        catch (ProtocolException)
        {
            return new UnknownOp122Request(fields, reader.Remaining, totalLength, true);
        }

        return new UnknownOp122Request(fields, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp122Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp122Request>
{
    public void Handle(ClientSession session, UnknownOp122Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp122", 122, "局内舞台包(语义未知)",
            request.ParseFailed
                ? "payload解析失败"
                : $"fields={AuditLog.List(request.Fields)}",
            request.TotalLength, session);
    }
}

// op 123 UnknownOp123Req：局内角色对象区域包（组包 0x465e65）。
// payload E1(疑自身槽位) Str(用途未知)。串性质未定性，只记长度。语义未知。
public sealed record UnknownOp123Request(int Slot, int StringLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp123Request>
{
    public static UnknownOp123Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var slot = -1;
        var stringLength = -1;
        try
        {
            slot = AuditParse.ByteOrNeg(ref reader);
            stringLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp123Request(slot, stringLength, reader.Remaining, totalLength, true);
        }

        return new UnknownOp123Request(slot, stringLength, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp123Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp123Request>
{
    public void Handle(ClientSession session, UnknownOp123Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp123", 123, "局内对象包(语义未知)",
            request.ParseFailed ? "payload解析失败" : $"slot={request.Slot} strLen={request.StringLength}",
            request.TotalLength, session);
    }
}

// op 128 UnknownOp128Req：局内舞台包（组包 0x548323），payload E1(混淆值)。语义未知。
public sealed record UnknownOp128Request(int Value, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp128Request>
{
    public static UnknownOp128Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var value = -1;
        try
        {
            value = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp128Request(value, reader.Remaining, totalLength, true);
        }

        return new UnknownOp128Request(value, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp128Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp128Request>
{
    public void Handle(ClientSession session, UnknownOp128Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp128", 128, "局内舞台包(语义未知)",
            request.ParseFailed ? "payload解析失败" : $"value={request.Value}",
            request.TotalLength, session);
    }
}

// op 129 TileLapReportReq：角色踩到 Lap 圈数检查点格子的上报
// （组包 0x4635ae 等三处）。payload E1 E1 E1，疑含自身槽位与新圈数。
// Lap 关联已证实，字段对应为推测。置信度高。
public sealed record TileLapReportRequest(
    IReadOnlyList<int> Fields,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<TileLapReportRequest>
{
    public static TileLapReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var fields = new List<int>();
        try
        {
            for (var i = 0; i < 3; i++)
            {
                fields.Add(AuditParse.ByteOrNeg(ref reader));
            }
        }
        catch (ProtocolException)
        {
            return new TileLapReportRequest(fields, reader.Remaining, totalLength, true);
        }

        return new TileLapReportRequest(fields, reader.Remaining, totalLength, false);
    }
}

public sealed class TileLapReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TileLapReportRequest>
{
    public void Handle(ClientSession session, TileLapReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "TileLapReport", 129, "Lap检查点上报",
            request.ParseFailed
                ? "payload解析失败"
                : $"fields={AuditLog.List(request.Fields)}",
            request.TotalLength, session);
    }
}

// op 130 BonusStageAckReq：对 S→C op 169 类型 1（BonusStage 转场）的确认回应
// （组包 0x55849f）。payload E1(1) 恒定，类型回显还是固定确认码未钉死。置信度高。
public sealed record BonusStageAckRequest(int Value, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BonusStageAckRequest>
{
    public static BonusStageAckRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var value = -1;
        try
        {
            value = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BonusStageAckRequest(value, reader.Remaining, totalLength, true);
        }

        return new BonusStageAckRequest(value, reader.Remaining, totalLength, false);
    }
}

public sealed class BonusStageAckHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BonusStageAckRequest>
{
    public void Handle(ClientSession session, BonusStageAckRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BonusStageAck", 130, "BonusStage确认",
            request.ParseFailed ? "payload解析失败" : $"value={request.Value}",
            request.TotalLength, session);
    }
}
