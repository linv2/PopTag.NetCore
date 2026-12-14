using System.Buffers;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Codec;

/// <summary>
/// SSD/SIM 块拼装小工具（块内字段皆为明文，勿用会 XOR 的 Encode1/2/4；op13 共用）。
/// 对照原 codec/SmartStream.kt 的 ByteArrayOutputStream 扩展，改为 ArrayBufferWriter 扩展。
/// </summary>
public static class SmartStream
{
    public static void WriteUInt8(this ArrayBufferWriter<byte> writer, int value)
    {
        var span = writer.GetSpan(1);
        span[0] = (byte)(value & 0xFF);
        writer.Advance(1);
    }

    public static void WriteUInt16LittleEndian(this ArrayBufferWriter<byte> writer, int value)
    {
        writer.WriteUInt8(value);
        writer.WriteUInt8(value >> 8);
    }

    public static void WriteUInt32LittleEndian(this ArrayBufferWriter<byte> writer, int value)
    {
        writer.WriteUInt8(value);
        writer.WriteUInt8(value >> 8);
        writer.WriteUInt8(value >> 16);
        writer.WriteUInt8(value >> 24);
    }

    /// <summary>IPv4 点分串按 BE 四字节写入。</summary>
    public static void WriteIPv4(this ArrayBufferWriter<byte> writer, string ip)
    {
        foreach (var part in ip.Split('.'))
        {
            writer.WriteUInt8(int.Parse(part));
        }
    }

    /// <summary>
    /// SIM 字符串格式 = [u32 LE 串长][MS936 字节]（客户端 CISmartStream::ReadString sub_78CE60），
    /// op1 MultiServerInit 的 multisvr.ssd 体也用这一套。
    /// </summary>
    public static void WriteSmartString(this ArrayBufferWriter<byte> writer, string value)
    {
        var bytes = ServerConstants.Acp.GetBytes(value);
        writer.WriteUInt32LittleEndian(bytes.Length);
        writer.Write(bytes);
    }
}
