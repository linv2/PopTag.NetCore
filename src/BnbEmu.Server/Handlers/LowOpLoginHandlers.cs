using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a1 低段未覆盖 C→S opcode 补齐（REA 反编译定性，2026-12-11）。
//
// 背景：opcode 清单（~/workspace/rea/opcode-inventory.md）a1 类中 ≤130 的
// 41 个包，opcode_recv.yaml 无名、服务端无 Handler。对照全部真机日志
// （2026-12-11 白天登录/大厅/房间/局内）41 个全部从未出现，故本批全部
// DEBUG 审计消费：将来真机触发时留下可读日志，而不是“找不到 Handler”。
// 语义/回应格式未钉死的一律不猜回应（错格式会让客户端崩溃/不同步）；
// 带客户端等待锁的（op 36/46/47/50/53/79）已在各注释标明，
// 真机出现时优先补真实回应。密码/证件/E-Key 等敏感串只记长度不落明文。
//
// 本文件：登录/注册段 op 3/12/13/14/32/33/34/35/36/46/47/49。
// 其余见 LowOpChatHandlers / LowOpItemLockHandlers / LowOpMiscHandlers。

// op 3 ConfirmIdReq：建角/注册对话框“确认 ID 是否可用”（组包 0x4cdda0/0x4cfa34）。
// 变体 A Str(ID) E1(0/1)，变体 B 只有 Str(ID)。E1 含义未钉死，S→C 回应包号未知；
// 真实逻辑须与建角流程（op 4/5/35/36）一并决策。置信度高。
public sealed record ConfirmIdRequest(string Id, int Flag, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ConfirmIdRequest>
{
    public static ConfirmIdRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var id = "";
        var flag = -1;
        try
        {
            id = AuditParse.StringOrEmpty(ref reader);
            flag = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new ConfirmIdRequest(id, flag, reader.Remaining, totalLength, true);
        }

        return new ConfirmIdRequest(id, flag, reader.Remaining, totalLength, false);
    }
}

public sealed class ConfirmIdHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ConfirmIdRequest>
{
    public void Handle(ClientSession session, ConfirmIdRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ConfirmId", 3, "确认ID可用",
            request.ParseFailed ? "payload解析失败" : $"id='{request.Id}' flag={request.Flag}",
            request.TotalLength, session);
    }
}

// op 12 DisconnectExistingReq：登录结果“已在别处登录”确认后请求断开既有连接
// （组包 0x61ef17/0x624962）。变体 A 逐角色发 Str(角色名)，变体 B 空包。置信度高。
public sealed record DisconnectExistingRequest(string Name, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<DisconnectExistingRequest>
{
    public static DisconnectExistingRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var name = "";
        try
        {
            name = AuditParse.StringOrEmpty(ref reader);
        }
        catch (ProtocolException)
        {
            return new DisconnectExistingRequest(name, reader.Remaining, totalLength, true);
        }

        return new DisconnectExistingRequest(name, reader.Remaining, totalLength, false);
    }
}

public sealed class DisconnectExistingHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DisconnectExistingRequest>
{
    public void Handle(ClientSession session, DisconnectExistingRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "DisconnectExisting", 12, "请求断开既有连接",
            request.ParseFailed ? "payload解析失败" : $"name='{request.Name}'",
            request.TotalLength, session);
    }
}

// op 13 SystemInfoReportReq：客户端系统信息上报（组包 0x509be2，已证实）。
// 成功 E1(1) Str(OS) Str(CPU) Str(内存KB) Str(DirectX) Str(显卡) E4(哈希) E4(耗时ms)；
// 采集失败只发 E1(0)。含机器指纹，只记标志与串长。
public sealed record SystemInfoReportRequest(
    int Ok,
    IReadOnlyList<int> StringLengths,
    int Hash,
    int CostMs,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<SystemInfoReportRequest>
{
    public static SystemInfoReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var ok = -1;
        var stringLengths = new List<int>();
        var hash = -1;
        var costMs = -1;
        try
        {
            ok = AuditParse.ByteOrNeg(ref reader);
            // OS/CPU/内存/DirectX/显卡五串含机器指纹，只记长度。
            for (var i = 0; i < 5; i++)
            {
                stringLengths.Add(AuditParse.StringLengthOrNeg(ref reader));
            }

            hash = AuditParse.Int32OrNeg(ref reader);
            costMs = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SystemInfoReportRequest(
                ok, stringLengths, hash, costMs, reader.Remaining, totalLength, true);
        }

        return new SystemInfoReportRequest(
            ok, stringLengths, hash, costMs, reader.Remaining, totalLength, false);
    }
}

public sealed class SystemInfoReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SystemInfoReportRequest>
{
    public void Handle(ClientSession session, SystemInfoReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SystemInfo", 13, "系统信息上报",
            request.ParseFailed
                ? "payload解析失败"
                : $"ok={request.Ok} strLens={AuditLog.List(request.StringLengths)} " +
                  $"hash={request.Hash} costMs={request.CostMs}",
            request.TotalLength, session);
    }
}

// op 14 MoveToChannelReq：请求移动到频道（回频道选择），空包（组包 0x4eaaea 等三处）。
// 客户端发后不等回应先切频道舞台（stage 10），预期服务端推频道列表 op 11/13/12；
// 完整回应序列未钉死，真机出现时优先核对。置信度高。
public sealed record MoveToChannelRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<MoveToChannelRequest>
{
    public static MoveToChannelRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new MoveToChannelRequest(reader.Remaining, totalLength, true);
        }

        return new MoveToChannelRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class MoveToChannelHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<MoveToChannelRequest>
{
    public void Handle(ClientSession session, MoveToChannelRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "MoveToChannel", 14, "请求移动到频道",
            request.ParseFailed ? "payload解析失败" : "",
            request.TotalLength, session);
    }
}

// op 32 EKeyCodeSubmitReq：电子钥匙（E-Key/OTP）对话框提交（组包 0x61a07b）。
// 由 S→C op 40 挑战触发，服务端不下发则永不发送。
// payload E1(count) + count×(Str(E-Key码) E1 E4)。码为敏感串，只记长度。置信度高。
// E-Key 码提交的单条：码只记长度，b/v 含义未钉死。
public sealed record EKeyCodeEntry(int CodeLength, int UnknownByte, int UnknownValue);

public sealed record EKeyCodeSubmitRequest(
    int Count,
    IReadOnlyList<EKeyCodeEntry> Items,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<EKeyCodeSubmitRequest>
{
    public static EKeyCodeSubmitRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var count = -1;
        var items = new List<EKeyCodeEntry>();
        try
        {
            count = AuditParse.ByteOrNeg(ref reader);
            for (var i = 0; i < count && i < 16 && reader.Remaining >= 2; i++)
            {
                items.Add(new EKeyCodeEntry(
                    AuditParse.StringLengthOrNeg(ref reader),
                    AuditParse.ByteOrNeg(ref reader),
                    AuditParse.Int32OrNeg(ref reader)));
            }
        }
        catch (ProtocolException)
        {
            return new EKeyCodeSubmitRequest(
                count, items, reader.Remaining, totalLength, true);
        }

        return new EKeyCodeSubmitRequest(
            count, items, reader.Remaining, totalLength, false);
    }
}

public sealed class EKeyCodeSubmitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<EKeyCodeSubmitRequest>
{
    public void Handle(ClientSession session, EKeyCodeSubmitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "EKey", 32, "E-Key码提交",
            request.ParseFailed
                ? "payload解析失败"
                : $"count={request.Count} items={AuditLog.List(request.Items.Select(
                    item => $"codeLen={item.CodeLength} b={item.UnknownByte} v={item.UnknownValue}"))}",
            request.TotalLength, session);
    }
}

// op 33 EKeyCipherSubmitReq：E-Key 对话框 cipher 版提交（组包 0x61b997）。
// 由 S→C op 41 类型 0x400/0x401 触发。payload E1(count) E1(rand) +
// count×(CipherStr(角色名) CipherStr(疑账号ID) Str(E-Key码) E1)。
// 全部串只记长度，cipher 串不原样记录。置信度高。
// E-Key cipher 提交的单条：三串（角色名/疑账号 ID/E-Key 码）全部只记长度。
public sealed record EKeyCipherEntry(
    int NameLength, int IdLength, int CodeLength, int UnknownByte);

public sealed record EKeyCipherSubmitRequest(
    int Count,
    int Rand,
    IReadOnlyList<EKeyCipherEntry> Items,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<EKeyCipherSubmitRequest>
{
    public static EKeyCipherSubmitRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var count = -1;
        var rand = -1;
        var items = new List<EKeyCipherEntry>();
        try
        {
            count = AuditParse.ByteOrNeg(ref reader);
            rand = AuditParse.ByteOrNeg(ref reader);
            for (var i = 0; i < count && i < 16 && reader.Remaining >= 2; i++)
            {
                items.Add(new EKeyCipherEntry(
                    AuditParse.CipherStringLengthOrNeg(ref reader),
                    AuditParse.CipherStringLengthOrNeg(ref reader),
                    AuditParse.StringLengthOrNeg(ref reader),
                    AuditParse.ByteOrNeg(ref reader)));
            }
        }
        catch (ProtocolException)
        {
            return new EKeyCipherSubmitRequest(
                count, rand, items, reader.Remaining, totalLength, true);
        }

        return new EKeyCipherSubmitRequest(
            count, rand, items, reader.Remaining, totalLength, false);
    }
}

public sealed class EKeyCipherSubmitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<EKeyCipherSubmitRequest>
{
    public void Handle(ClientSession session, EKeyCipherSubmitRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "EKey", 33, "E-Key cipher提交",
            request.ParseFailed
                ? "payload解析失败"
                : $"count={request.Count} rand={request.Rand} items={AuditLog.List(request.Items.Select(
                    item => $"nameLen={item.NameLength} idLen={item.IdLength} " +
                            $"codeLen={item.CodeLength} b={item.UnknownByte}"))}",
            request.TotalLength, session);
    }
}

// op 34 FindIdCheckReq：找回账号类对话框按 ID/PTID 查询（组包 0x4d4382/0x4d457e）。
// payload E1(0=ID/1=PTID) Str(ID)。语义推测，S→C 回应未知。
public sealed record FindIdCheckRequest(int Type, string Id, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<FindIdCheckRequest>
{
    public static FindIdCheckRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var type = -1;
        var id = "";
        try
        {
            type = AuditParse.ByteOrNeg(ref reader);
            id = AuditParse.StringOrEmpty(ref reader);
        }
        catch (ProtocolException)
        {
            return new FindIdCheckRequest(type, id, reader.Remaining, totalLength, true);
        }

        return new FindIdCheckRequest(type, id, reader.Remaining, totalLength, false);
    }
}

public sealed class FindIdCheckHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<FindIdCheckRequest>
{
    public void Handle(ClientSession session, FindIdCheckRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "FindId", 34, "按ID/PTID查询",
            request.ParseFailed ? "payload解析失败" : $"type={request.Type} id='{request.Id}'",
            request.TotalLength, session);
    }
}

// op 35 NewUserRegisterFinalReq：注册最终提交（组包 0x4d46ac）。
// payload Str(ID) Str(密码) Str(PTID) Str Str E1(性别) Str Str，
// 由 S→C 回应 case 3 触发。密码/PTID 只记长度。置信度高。
public sealed record NewUserRegisterFinalRequest(string Id, int PasswordLength, int PtidLength, int String4Length, int String5Length, int Gender, int String6Length, int String7Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<NewUserRegisterFinalRequest>
{
    public static NewUserRegisterFinalRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var id = "";
        var passwordLength = -1;
        var ptidLength = -1;
        var string4Length = -1;
        var string5Length = -1;
        var gender = -1;
        var string6Length = -1;
        var string7Length = -1;
        try
        {
            id = AuditParse.StringOrEmpty(ref reader);
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
            ptidLength = AuditParse.StringLengthOrNeg(ref reader);
            string4Length = AuditParse.StringLengthOrNeg(ref reader);
            string5Length = AuditParse.StringLengthOrNeg(ref reader);
            gender = AuditParse.ByteOrNeg(ref reader);
            string6Length = AuditParse.StringLengthOrNeg(ref reader);
            string7Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new NewUserRegisterFinalRequest(id, passwordLength, ptidLength, string4Length, string5Length, gender, string6Length, string7Length, reader.Remaining, totalLength, true);
        }

        return new NewUserRegisterFinalRequest(id, passwordLength, ptidLength, string4Length, string5Length, gender, string6Length, string7Length, reader.Remaining, totalLength, false);
    }
}

public sealed class NewUserRegisterFinalHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<NewUserRegisterFinalRequest>
{
    public void Handle(ClientSession session, NewUserRegisterFinalRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "NewUserRegister", 35, "注册最终提交",
            request.ParseFailed ? "payload解析失败" : $"id='{request.Id}' pwLen={request.PasswordLength} ptidLen={request.PtidLength} s4Len={request.String4Length} s5Len={request.String5Length} gender={request.Gender} s6Len={request.String6Length} s7Len={request.String7Length}",
            request.TotalLength, session);
    }
}

// op 36 NewUserRegisterReq：注册第一步提交（组包 0x4d5234，按钮 0x1779）。
// payload Str(密码) Str(PTID) E1(性别)，ID 不在此包。
// ⚠ 有客户端等待锁（保护整数置 1 期待回应解锁），不回应对话框会卡住；
// 回应格式未钉死，真机出现时优先处理。密码/PTID 只记长度。置信度高。
public sealed record NewUserRegisterRequest(int PasswordLength, int PtidLength, int Gender, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<NewUserRegisterRequest>
{
    public static NewUserRegisterRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var passwordLength = -1;
        var ptidLength = -1;
        var gender = -1;
        try
        {
            passwordLength = AuditParse.StringLengthOrNeg(ref reader);
            ptidLength = AuditParse.StringLengthOrNeg(ref reader);
            gender = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new NewUserRegisterRequest(passwordLength, ptidLength, gender, reader.Remaining, totalLength, true);
        }

        return new NewUserRegisterRequest(passwordLength, ptidLength, gender, reader.Remaining, totalLength, false);
    }
}

public sealed class NewUserRegisterHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<NewUserRegisterRequest>
{
    public void Handle(ClientSession session, NewUserRegisterRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "NewUserRegister", 36, "注册第一步提交(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"pwLen={request.PasswordLength} ptidLen={request.PtidLength} gender={request.Gender}",
            request.TotalLength, session);
    }
}

// op 46 FindPasswordReq：找回密码提交（组包 0x4cca9b），payload Str Str Str，
// 中间串特定条件下先 cipher 变换再 EncodeStr（疑密码/证件号），三串只记长度。
// ⚠ 有等待锁（保护整数置 1），不回应对话框会卡住。置信度高。
public sealed record FindPasswordRequest(
    IReadOnlyList<int> StringLengths,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<FindPasswordRequest>
{
    public static FindPasswordRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var stringLengths = new List<int>();
        try
        {
            // 三串疑含密码/证件号，只记长度。
            for (var i = 0; i < 3; i++)
            {
                stringLengths.Add(AuditParse.StringLengthOrNeg(ref reader));
            }
        }
        catch (ProtocolException)
        {
            return new FindPasswordRequest(
                stringLengths, reader.Remaining, totalLength, true);
        }

        return new FindPasswordRequest(
            stringLengths, reader.Remaining, totalLength, false);
    }
}

public sealed class FindPasswordHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<FindPasswordRequest>
{
    public void Handle(ClientSession session, FindPasswordRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "FindPassword", 46, "找回密码提交(有等待锁)",
            request.ParseFailed
                ? "payload解析失败"
                : $"strLens={AuditLog.List(request.StringLengths)}",
            request.TotalLength, session);
    }
}

// op 47 CheckSsnReq：实名+证件号（SSN）校验请求（组包 0x4cb917，已证实）。
// payload Str(实名) Str(证件号)，只记长度。
// ⚠ 有节流锁+超时提示（ErrorCheckSSN/TimeOut），不回应会走超时分支。
public sealed record CheckSsnRequest(int NameLength, int SerialLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<CheckSsnRequest>
{
    public static CheckSsnRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var nameLength = -1;
        var serialLength = -1;
        try
        {
            nameLength = AuditParse.StringLengthOrNeg(ref reader);
            serialLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new CheckSsnRequest(nameLength, serialLength, reader.Remaining, totalLength, true);
        }

        return new CheckSsnRequest(nameLength, serialLength, reader.Remaining, totalLength, false);
    }
}

public sealed class CheckSsnHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<CheckSsnRequest>
{
    public void Handle(ClientSession session, CheckSsnRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "CheckSsn", 47, "实名证件校验(有节流锁)",
            request.ParseFailed ? "payload解析失败" : $"nameLen={request.NameLength} serialLen={request.SerialLength}",
            request.TotalLength, session);
    }
}

// op 49 ContractAgreeReq：同意服务条款通知，空包（组包 0x61ed90）。
// 登录成功后条款对话框点同意才发，紧接着发 op 11 进频道。置信度高。
public sealed record ContractAgreeRequest(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ContractAgreeRequest>
{
    public static ContractAgreeRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new ContractAgreeRequest(reader.Remaining, totalLength, true);
        }

        return new ContractAgreeRequest(reader.Remaining, totalLength, false);
    }
}

public sealed class ContractAgreeHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ContractAgreeRequest>
{
    public void Handle(ClientSession session, ContractAgreeRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ContractAgree", 49, "同意服务条款",
            request.ParseFailed ? "payload解析失败" : "",
            request.TotalLength, session);
    }
}
