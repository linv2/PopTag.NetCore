namespace BnbEmu.Server.Codec;

/// <summary>
/// 客户端 CRC32 变体：多项式 0x04C11DB7、MSB 优先（非反射）、初值由调用方传入、无末异或。
/// 与 BCL/标准 zlib CRC32（反射、初值 0xFFFFFFFF、末异或）不兼容，故自研；对照原 codec/CRC32.kt。
/// </summary>
public static class Crc32
{
    private static readonly int[] Table = BuildTable();

    private static int[] BuildTable()
    {
        var table = new int[256];
        for (var i = 0; i < 256; i++)
        {
            var v = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                v = (v & int.MinValue) != 0 ? (v << 1) ^ 0x04C11DB7 : v << 1;
            }

            table[i] = v;
        }

        return table;
    }

    /// <summary>以 <paramref name="key"/> 为初值增量计算，返回有符号 32 位结果（与原版 Int 语义一致）。</summary>
    public static int Update(int key, ReadOnlySpan<byte> data)
    {
        var crc = key;
        foreach (var b in data)
        {
            var index = (b ^ (crc >>> 24)) & 0xFF;
            crc = Table[index] ^ (crc << 8);
        }

        return crc;
    }
}
