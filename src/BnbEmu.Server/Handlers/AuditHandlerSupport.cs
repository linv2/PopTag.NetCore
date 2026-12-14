using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 审计消费 handler 的共用骨架（对照原 LowOpLoginHandlers.kt 的 auditLowOp / strLenOrNeg）。
//
// 背景：a1 低段与 a 类高段共一百余个 C→S opcode 经 REA 反编译定性后，
// 对照全部真机日志从未出现，语义/回应格式未钉死。原版处理是容错解码出摘要串、
// DEBUG 落日志、跳过剩余字节、不回包——将来真机触发时留下可读日志，
// 而不是「找不到 Handler」或猜错回应格式让客户端崩溃/不同步。
// 移植后解码在入站实体 Parse 层完成（宽容语义逐项保留），handler 只落审计日志。
//
// 敏感串（密码/证件/E-Key/聊天正文等）只记长度不落明文；
// 声明串长越界等畸形包在 Parse 层捕获为 ParseFailed，摘要记「payload解析失败」，
// 与原版 runCatching 兜底一致，绝不因审计包断线。
internal static class AuditParse
{
    // 容错读 E1：剩余不足返回 -1（原 `if (readableBytes() >= 1) Decode1 else -1`）。
    public static int ByteOrNeg(ref PacketReader reader) =>
        reader.Remaining >= 1 ? reader.ReadByte() : -1;

    // 容错读 E2：剩余不足返回 -1。
    public static int UInt16OrNeg(ref PacketReader reader) =>
        reader.Remaining >= 2 ? reader.ReadUInt16() : -1;

    // 容错读 E4：剩余不足返回 -1。
    public static int Int32OrNeg(ref PacketReader reader) =>
        reader.Remaining >= 4 ? reader.ReadInt32() : -1;

    // 容错读普通串：剩余不足 2B 返回空串；声明长度越界抛 ProtocolException，
    // 由实体 Parse 捕获为 ParseFailed（原版 DecodeStr 越界抛错、auditLowOp 兜底）。
    public static string StringOrEmpty(ref PacketReader reader) =>
        reader.Remaining >= 2 ? reader.ReadString() : "";

    // 容错读 cipher 串：剩余不足 2B 返回空串；声明长度由 ReadCipherString clamp，不越界。
    public static string StringOrEmptyCipher(ref PacketReader reader) =>
        reader.Remaining >= 2 ? reader.ReadCipherString() : "";

    // 容错读普通串长度（敏感串专用，不取明文）；字节不足返回 -1（原 strLenOrNeg）。
    public static int StringLengthOrNeg(ref PacketReader reader) =>
        reader.Remaining >= 2 ? reader.ReadString().Length : -1;

    // 容错读 cipher 串长度（不取明文）；字节不足返回 -1。
    // ReadCipherString 本身 clamp 声明长度到剩余字节（原版语义），不会越界。
    public static int CipherStringLengthOrNeg(ref PacketReader reader) =>
        reader.Remaining >= 2 ? reader.ReadCipherString().Length : -1;

    // 剩余字节的十六进制摘要（未知变体尾字节审计用，空格分隔大写 hex，
    // 对照原 ByteBufUtil.hexDump(...).chunked(2).joinToString(" ")）。
    public static string RemainingHex(ref PacketReader reader)
    {
        if (reader.Remaining <= 0)
        {
            return "";
        }

        var bytes = reader.ReadRawBytes(reader.Remaining);
        return string.Join(" ", bytes.Select(b => b.ToString("X2")));
    }
}

// 审计日志落点：格式与原 auditLowOp 一致，
// "[tag] opN desc summary total=NB from=addr playerId=id（审计消费，未实现）"。
internal static class AuditLog
{
    public static void Log(
        ILogger? logger,
        string tag,
        int opcode,
        string description,
        string summary,
        int totalLength,
        ClientSession session)
    {
        logger?.LogDebug(
            "[{Tag}] op{Opcode} {Description} {Summary} total={TotalLength}B " +
            "from={Remote} playerId={PlayerId}（审计消费，未实现）",
            tag, opcode, description, summary, totalLength,
            session.RemoteEndPoint, session.PlayerId);
    }

    // Kotlin List.toString 形态 "[1, 2, 3]"，审计摘要里的列表字段沿用此格式。
    public static string List<T>(IEnumerable<T> items) =>
        "[" + string.Join(", ", items) + "]";
}
