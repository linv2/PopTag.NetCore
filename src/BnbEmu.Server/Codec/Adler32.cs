namespace BnbEmu.Server.Codec;

/// <summary>
/// Adler-32 校验和。客户端内部校验（CA.exe sub_74EE50 / sub_78BB60）采用初值 a=0、b=0 的变体
/// （标准 zlib Adler-32 的 a 初值为 1），模数 65521，故自研；对照原 codec/Adler32.kt。
/// 注意 passport 容器用的是标准 Adler-32（a 初值 1），见 <see cref="ComputeStandard"/>。
/// </summary>
public static class Adler32
{
    public const int Modulus = 65521;
    private const int SsdBlockMarker = 0x18;

    /// <summary>初值 a=0、b=0 的客户端变体（对应 CA.exe sub_74EE50），返回 (b&lt;&lt;16)|a。</summary>
    public static int ComputeZero(ReadOnlySpan<byte> data)
    {
        var a = 0;
        var b = 0;
        foreach (var x in data)
        {
            a = (a + x) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }

    /// <summary>标准 RFC1950 Adler-32（a 初值 1），passport 容器校验用。</summary>
    public static int ComputeStandard(ReadOnlySpan<byte> data)
    {
        var a = 1;
        var b = 0;
        foreach (var x in data)
        {
            a = (a + x) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }

    /// <summary>
    /// SSD 数据块校验和（对应 CA.exe sub_78C120 -&gt; sub_78BB60）：
    /// 块结构 [0]=0x18、[1..4]=u32le 数据区长度 len、[5..5+len-1]=数据载荷，校验从偏移 5 起算 len 字节。
    /// </summary>
    public static int ComputeSsdBlock(ReadOnlySpan<byte> block)
    {
        if (block.Length < 6 || block[0] != SsdBlockMarker)
        {
            throw new InvalidOperationException(
                $"非法 SSD 块: size={block.Length}, marker={(block.Length > 0 ? block[0] : -1)}");
        }

        var len = block[1] | (block[2] << 8) | (block[3] << 16) | (block[4] << 24);
        if (len < 0 || 5 + len != block.Length)
        {
            throw new InvalidOperationException($"SSD 块长度不符: header={len}, size={block.Length}");
        }

        return ComputeZero(block.Slice(5, len));
    }
}
