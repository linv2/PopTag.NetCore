using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 出站包共用的块拼装小工具：SSD 资料块明文一律先拼好再统一经 SsdCodec.Encode 变换，
// 调用方不预写线上字节（尾部余数的混淆形态由变换统一产生，与原版 ssdEncode 一致）。
internal static class PacketEncoding
{
    // 明文负载 → 未压缩/压缩 SSD 块 → 线上混淆字节（原 ssdEncode(buildSsdBlock(plain, compress)))。
    public static byte[] SsdBlob(ReadOnlySpan<byte> plain, bool compress = true) =>
        SsdCodec.Encode(SsdCodec.BuildBlock(plain, compress));

    // 已是完整 SSD 块（含块头）时只做线上变换（原 ssdEncode(block)）。
    public static byte[] SsdWire(byte[] block) => SsdCodec.Encode(block);

    // 在 ArrayBufferWriter 上拼明文块并取回字节数组。
    public static byte[] BuildPlain(Action<ArrayBufferWriter<byte>> build)
    {
        var writer = new ArrayBufferWriter<byte>();
        build(writer);
        return writer.WrittenSpan.ToArray();
    }

    // 块内字符串：u32 LE 串长 + MS936 字节（CISmartStream::ReadString），与 SmartStream.WriteSmartString 同义，
    // 这里给 MemoryStream 拼装路径用。
    public static void WriteSmartString(Stream output, string value)
    {
        var bytes = ServerConstants.Acp.GetBytes(value ?? "");
        WriteU32Le(output, bytes.Length);
        output.Write(bytes, 0, bytes.Length);
    }

    public static void WriteU8(Stream output, int value) => output.WriteByte((byte)(value & 0xFF));

    public static void WriteU16Le(Stream output, int value)
    {
        WriteU8(output, value);
        WriteU8(output, value >> 8);
    }

    public static void WriteU32Le(Stream output, int value)
    {
        WriteU8(output, value);
        WriteU8(output, value >> 8);
        WriteU8(output, value >> 16);
        WriteU8(output, value >> 24);
    }

    public static void WriteIPv4(Stream output, string ip)
    {
        foreach (var part in ip.Split('.'))
        {
            WriteU8(output, int.Parse(part));
        }
    }

    // 模板/blob 字段长度校验：抓包原样重放的块长度不符时立即抛错，避免发出错位包。
    public static byte[] RequireLength(byte[]? bytes, int expected, string fieldName)
    {
        if (bytes is null || bytes.Length != expected)
        {
            throw new ArgumentException(
                $"{fieldName} 长度须为 {expected} 字节，实得 {bytes?.Length ?? -1}", fieldName);
        }

        return bytes.ToArray();
    }

    // 十六进制模板串 → 字节（原 EncodeBuffer(String) 的 toBA：去 '|' 与空白后按 hex 解析）。
    public static byte[] Hex(string hex) => HexBytes.Parse(hex);
}
