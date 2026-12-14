using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a1 低段补齐：物品锁段 op 50/51/52/53。
// 背景与分档见 LowOpLoginHandlers.kt 文件头。
// 锁密码/密保答案全部只记长度，严禁落明文。

// op 50 ItemLockSetReq：设置物品锁密码+密保问答（组包 0x4a1ef7，语义已证实）。
// payload E1(疑锁类型) E2(密保问题索引) Str(锁密码) Str(密保答案)，两串顺序推测。
// S→C 回应读结果字节（0=成功 ItemLockSetOK）。
// ⚠ 有等待锁（this+0x568 置 1），不回应对话框会卡住；回应完整格式未钉死。
public sealed record ItemLockSetRequest(int Type, int Question, int PasswordLength, int AnswerLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ItemLockSetRequest>
{
    public static ItemLockSetRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var type = -1;
        var question = -1;
        var passwordLength = -1;
        var answerLength = -1;
        try
        {
            type = AuditParse.ByteOrNeg(ref reader);
            question = AuditParse.UInt16OrNeg(ref reader);
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
            answerLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ItemLockSetRequest(type, question, passwordLength, answerLength, reader.Remaining, totalLength, true);
        }

        return new ItemLockSetRequest(type, question, passwordLength, answerLength, reader.Remaining, totalLength, false);
    }
}

public sealed class ItemLockSetHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ItemLockSetRequest>
{
    public void Handle(ClientSession session, ItemLockSetRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ItemLockSet", 50, "设置物品锁(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"type={request.Type} question={request.Question} pwLen={request.PasswordLength} answerLen={request.AnswerLength}",
            request.TotalLength, session);
    }
}

// op 51 ItemLockPasswordReq：物品锁密码验证类操作（组包 0x653f6a/0x65432a）。
// payload E1(action：0=删除物品锁，2=疑临时解锁) E1(疑物品分类) Str(密码)。
// 置信度高。
public sealed record ItemLockPasswordRequest(int Action, int Category, int PasswordLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ItemLockPasswordRequest>
{
    public static ItemLockPasswordRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var action = -1;
        var category = -1;
        var passwordLength = -1;
        try
        {
            action = AuditParse.ByteOrNeg(ref reader);
            category = AuditParse.ByteOrNeg(ref reader);
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ItemLockPasswordRequest(action, category, passwordLength, reader.Remaining, totalLength, true);
        }

        return new ItemLockPasswordRequest(action, category, passwordLength, reader.Remaining, totalLength, false);
    }
}

public sealed class ItemLockPasswordHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ItemLockPasswordRequest>
{
    public void Handle(ClientSession session, ItemLockPasswordRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ItemLockPassword", 51, "物品锁密码验证",
            request.ParseFailed ? "payload解析失败" : $"action={request.Action} category={request.Category} pwLen={request.PasswordLength}",
            request.TotalLength, session);
    }
}

// op 52 ChangeItemLockPasswordReq：修改物品锁密码（组包 0x6540b0 等两处）。
// payload E1(疑锁槽位) Str(新密码)。置信度高。
public sealed record ChangeItemLockPasswordRequest(int Slot, int PasswordLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ChangeItemLockPasswordRequest>
{
    public static ChangeItemLockPasswordRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var slot = -1;
        var passwordLength = -1;
        try
        {
            slot = AuditParse.ByteOrNeg(ref reader);
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ChangeItemLockPasswordRequest(slot, passwordLength, reader.Remaining, totalLength, true);
        }

        return new ChangeItemLockPasswordRequest(slot, passwordLength, reader.Remaining, totalLength, false);
    }
}

public sealed class ChangeItemLockPasswordHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ChangeItemLockPasswordRequest>
{
    public void Handle(ClientSession session, ChangeItemLockPasswordRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ChangeItemLockPassword", 52, "修改物品锁密码",
            request.ParseFailed ? "payload解析失败" : $"slot={request.Slot} pwLen={request.PasswordLength}",
            request.TotalLength, session);
    }
}

// op 53 FindItemLockPasswordReq：物品锁找回密码，提交密保答案
// （组包 0x48649a，语义与回应已证实）。
// payload E1 E2(疑密保问题id) Str(答案)；S→C op 53 回 E1 结果码
// （0=成功、8=答案错、9=异常失败）。
// ⚠ 有防重复提交锁，不回应对话框不关；真机出现时可按结果码格式补真实回应。
public sealed record FindItemLockPasswordRequest(int UnknownB, int Question, int AnswerLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<FindItemLockPasswordRequest>
{
    public static FindItemLockPasswordRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknownB = -1;
        var question = -1;
        var answerLength = -1;
        try
        {
            unknownB = AuditParse.ByteOrNeg(ref reader);
            question = AuditParse.UInt16OrNeg(ref reader);
            answerLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new FindItemLockPasswordRequest(unknownB, question, answerLength, reader.Remaining, totalLength, true);
        }

        return new FindItemLockPasswordRequest(unknownB, question, answerLength, reader.Remaining, totalLength, false);
    }
}

public sealed class FindItemLockPasswordHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<FindItemLockPasswordRequest>
{
    public void Handle(ClientSession session, FindItemLockPasswordRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "FindItemLockPassword", 53, "物品锁找回密码(有提交锁)",
            request.ParseFailed ? "payload解析失败" : $"b={request.UnknownB} question={request.Question} answerLen={request.AnswerLength}",
            request.TotalLength, session);
    }
}
