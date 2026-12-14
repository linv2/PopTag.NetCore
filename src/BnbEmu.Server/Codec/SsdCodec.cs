using System.IO.Compression;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Codec;

/// <summary>
/// 0x75DAF0 SSD 资料块变换与块组装（对照原 codec/SsdCodec.kt）。
/// 客户端 sub_75DAF0 对整块从偏移 0 一次性反混淆，近 30 处调用点共用，不分 opcode；
/// 这里是它的逆变换：4B 一组 LE 读明文 ^0x96CA5395 按 BE 写回，余 2B LE ^0xA569 按 BE 写，余 1B ^0x5A。
/// 所有 builder（op1/op2/op11/op12/op13/op51/op60/op65/op210 的块、op72/op81 的名令牌）只产出纯明文，
/// 尾部不足 4B 的余数一律由本类统一编码，调用方不需也不得预写线上字节；
/// 线上的 a5 69 5a / a5 69 / 5a 都是明文 0 经尾部编码的结果。
/// 压缩用 BCL zlib（ZLibStream，level-9 对应 CompressionLevel.SmallestSize），与客户端 sub_74C020(...,9) 一致。
/// </summary>
public static class SsdCodec
{
    public const int BlockMarker = 0x18;

    /// <summary>明文块 → 线上混淆字节（sub_75DAF0 的逆变换）。</summary>
    public static byte[] Encode(ReadOnlySpan<byte> plain)
    {
        var output = new byte[plain.Length];
        var i = 0;
        while (i + 4 <= plain.Length)
        {
            var le = plain[i] | (plain[i + 1] << 8) | (plain[i + 2] << 16) | (plain[i + 3] << 24);
            var enc = le ^ BufferManipulator.XorInt32;
            output[i] = (byte)(enc >> 24);
            output[i + 1] = (byte)(enc >> 16);
            output[i + 2] = (byte)(enc >> 8);
            output[i + 3] = (byte)enc;
            i += 4;
        }

        // 尾部余数：余 2B/3B 先 Encode2 头 2B，再 Encode1 最后 1B；余 1B 只 Encode1。
        if (plain.Length - i >= 2)
        {
            var w = plain[i] | (plain[i + 1] << 8);
            var enc = w ^ BufferManipulator.XorUInt16;
            output[i] = (byte)(enc >> 8);
            output[i + 1] = (byte)enc;
            i += 2;
        }

        if (i < plain.Length)
        {
            output[i] = (byte)(plain[i] ^ BufferManipulator.XorByte);
        }

        return output;
    }

    /// <summary><see cref="Encode"/> 的逆变换：4B 一块 BE 读 ^0x96CA5395 按 LE 写回，尾 2B BE ^0xA569，尾 1B ^0x5A。</summary>
    public static byte[] Decode(ReadOnlySpan<byte> token)
    {
        var dst = new byte[token.Length];
        var i = 0;
        while (i + 4 <= token.Length)
        {
            var be = (token[i] << 24) | (token[i + 1] << 16) | (token[i + 2] << 8) | token[i + 3];
            var dec = be ^ BufferManipulator.XorInt32;
            dst[i] = (byte)dec;
            dst[i + 1] = (byte)(dec >> 8);
            dst[i + 2] = (byte)(dec >> 16);
            dst[i + 3] = (byte)(dec >> 24);
            i += 4;
        }

        while (i < token.Length)
        {
            if (token.Length - i >= 2)
            {
                var be = (token[i] << 8) | token[i + 1];
                var dec = be ^ BufferManipulator.XorUInt16;
                dst[i] = (byte)dec;
                dst[i + 1] = (byte)(dec >> 8);
                i += 2;
            }
            else
            {
                dst[i] = (byte)(token[i] ^ BufferManipulator.XorByte);
                i += 1;
            }
        }

        return dst;
    }

    /// <summary>
    /// 角色名令牌 = 0x75DAF0 变换后的名字字节，与 SSD 资料块同源，统一走 <see cref="Encode"/>。
    /// 3B 尾 = 2B 尾 + 1B 尾（由 7B 名样本对出，与 4/5/6B 名样本回编码逐字节一致）。
    /// </summary>
    public static byte[] EncodeName(string name) => Encode(ServerConstants.Acp.GetBytes(name));

    /// <summary>
    /// <see cref="EncodeName"/> 的逆变换。C→S 字符串字段（聊天文字 op18、会话密钥 op297 等）
    /// 客户端也用同一套令牌变换送出（实测 "asf" → D6 08 3C），服务端要拿到明文才能处理/转发。
    /// </summary>
    public static string DecodeName(ReadOnlySpan<byte> token) =>
        ServerConstants.Acp.GetString(Decode(token));

    /// <summary>
    /// 组装 SSD 块（对应客户端 sub_78BC60 / sub_78C120 / sub_78BB60）：
    /// compress 且 compressed+4 &lt; plain 时写 [0x18][u32le(5+compressed)][0x01][u32le(plain)][compressed]，
    /// 否则写未压缩块 [0x18][u32le(1+plain)][0x00][plain]。
    /// </summary>
    public static byte[] BuildBlock(ReadOnlySpan<byte> plain, bool compress = true)
    {
        byte[]? compressed = compress && plain.Length > 0 ? ZlibCompress(plain) : null;
        var useCompressed = compressed is not null && compressed.Length + 4 < plain.Length;
        var payloadLen = useCompressed ? compressed!.Length + 5 : plain.Length + 1;
        var output = new byte[5 + payloadLen];
        output[0] = BlockMarker;
        output[1] = (byte)payloadLen;
        output[2] = (byte)(payloadLen >> 8);
        output[3] = (byte)(payloadLen >> 16);
        output[4] = (byte)(payloadLen >> 24);
        if (useCompressed)
        {
            output[5] = 1;
            output[6] = (byte)plain.Length;
            output[7] = (byte)(plain.Length >> 8);
            output[8] = (byte)(plain.Length >> 16);
            output[9] = (byte)(plain.Length >> 24);
            compressed!.CopyTo(output, 10);
        }
        else
        {
            output[5] = 0;
            plain.CopyTo(output.AsSpan(6));
        }

        return output;
    }

    /// <summary>zlib level-9 压缩（含标准 2B zlib 头 + deflate 流 + 4B Adler-32 尾），与客户端 sub_74C020(...,9) 一致。</summary>
    public static byte[] ZlibCompress(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// 解析 SSD 块并还原明文负载（对应客户端 sub_78C120 -&gt; sub_78BB60）：
    /// 块头 [0x18][u32le(blockLen)][compressFlag]，要求 blockLen == 总长-5；
    /// flag=0 直接返回载荷，flag=1 读 u32le 原始长度后 zlib 解压。
    /// </summary>
    public static byte[] UnpackBlock(ReadOnlySpan<byte> block)
    {
        if (block.Length < 6)
        {
            throw new ArgumentException($"SSD 块长度不足: size={block.Length}");
        }

        if (block[0] != BlockMarker)
        {
            throw new ArgumentException($"SSD 块魔数非法: 0x{block[0]:X}");
        }

        var blockLen = block[1] | (block[2] << 8) | (block[3] << 16) | (block[4] << 24);
        if (blockLen < 1 || 5 + blockLen != block.Length)
        {
            throw new ArgumentException($"SSD 块长度不符: header={blockLen}, size={block.Length}");
        }

        return block[5] switch
        {
            0 => block[6..].ToArray(),
            1 => UnpackCompressed(block),
            var flag => throw new ArgumentException($"未知 SSD 压缩标志: {flag}"),
        };
    }

    private static byte[] UnpackCompressed(ReadOnlySpan<byte> block)
    {
        if (block.Length < 10)
        {
            throw new ArgumentException("压缩 SSD 块缺少原始长度字段");
        }

        var rawSize = block[6] | (block[7] << 8) | (block[8] << 16) | (block[9] << 24);
        if (rawSize < 0)
        {
            throw new ArgumentException($"压缩 SSD 块原始长度非法: rawSize={rawSize}");
        }

        return ZlibDecompress(block[10..], rawSize);
    }

    public static byte[] ZlibDecompress(ReadOnlySpan<byte> data, int expectedSize)
    {
        using var input = new MemoryStream(data.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        var output = new byte[expectedSize];
        var pos = 0;
        while (pos < expectedSize)
        {
            var n = zlib.Read(output, pos, expectedSize - pos);
            if (n == 0)
            {
                break;
            }

            pos += n;
        }

        if (pos != expectedSize)
        {
            throw new ArgumentException($"SSD zlib 解压不完整: got={pos}, expected={expectedSize}");
        }

        return output;
    }
}
