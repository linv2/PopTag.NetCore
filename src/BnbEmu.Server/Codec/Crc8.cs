namespace BnbEmu.Server.Codec;

/// <summary>
/// 客户端 CRC8（多项式 0x07、初值即 key 的低 8 位、算在明文 payload 上）。
/// 非标准参数组合（key 参与初值），.NET BCL 无对应实现，故自研；逐字节对照原 codec/CRC8.kt。
/// </summary>
public static class Crc8
{
    private static readonly byte[] Table = BuildTable();

    private static byte[] BuildTable()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var v = i;
            for (var bit = 0; bit < 8; bit++)
            {
                v = (v & 0x80) != 0 ? (v << 1) ^ 7 : v << 1;
            }

            table[i] = (byte)(v & 0xFF);
        }

        return table;
    }

    /// <summary>以 <paramref name="key"/> 低 8 位为初值计算 CRC8，返回 0..255。</summary>
    public static int Update(int key, ReadOnlySpan<byte> data)
    {
        var crc = key & 0xFF;
        foreach (var b in data)
        {
            crc = Table[crc ^ b];
        }

        return crc;
    }
}
