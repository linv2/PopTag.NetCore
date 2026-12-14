namespace BnbEmu.Server.Codec;

/// <summary>
/// 字段混淆常量（原 netty/PKT.kt 的 BufferManipulator）：
/// Encode1 ^0x5A / Encode2 ^0xA569（BE16）/ Encode4 ^0x96CA5395（BE32）。
/// 字符串长度恒为 Encode2（2 字节）——虽然是 degree-3 帧，串长不是 4 字节。
/// </summary>
public static class BufferManipulator
{
    public const int XorByte = 0x5A;
    public const int XorUInt16 = 0xA569;
    public const int XorInt32 = unchecked((int)0x96CA5395);
}

/// <summary>十六进制字符串转字节（原 PKT.kt 的 String.toBA，容忍 '|' 与空白分隔）。</summary>
public static class HexBytes
{
    public static byte[] Parse(string hex)
    {
        var clean = hex.Replace("|", "").Replace(" ", "").Replace("\t", "").Replace("\r", "").Replace("\n", "");
        if (clean.Length % 2 != 0)
        {
            throw new FormatException($"十六进制串长度必须为偶数: {clean.Length}");
        }

        var bytes = new byte[clean.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
        }

        return bytes;
    }
}
