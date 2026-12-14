using System.Buffers.Binary;

namespace BnbEmu.Server.Codec;

/// <summary>
/// 帧 payload 流加密 simpleStreamEncrypt3 / Decrypt3（key=seq，逐包重启）。
/// 客户端私有变换（常量 0x53351D9C / 0x63CAACE3、明文块反馈），无标准库对应，故自研；
/// 逐字节对照原 netty/SimpleStream.kt。注意 key 传入完整 seq（不取低 8 位），seq&gt;255 时与 CRC8 key 不同。
/// </summary>
public static class SimpleStream
{
    private const int KeyXorConstant = 0x53351D9C;
    private const int KeyStepConstant = 0x63CAACE3;

    /// <summary>就地加密。</summary>
    public static void Encrypt3(Span<byte> data, int key)
    {
        var blockCount = data.Length >> 2;
        var remaining = data.Length & 3;
        var modifiedKey = key ^ KeyXorConstant;

        if (blockCount > 0)
        {
            var pastBlockPlain = BinaryPrimitives.ReadInt32LittleEndian(data);
            BinaryPrimitives.WriteInt32LittleEndian(data, modifiedKey ^ pastBlockPlain);
            for (var i = 1; i < blockCount; i++)
            {
                modifiedKey -= KeyStepConstant;
                var offset = i * 4;
                var currentBlock = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                BinaryPrimitives.WriteInt32LittleEndian(
                    data[offset..], modifiedKey ^ currentBlock ^ pastBlockPlain);
                pastBlockPlain = currentBlock;
            }

            modifiedKey = pastBlockPlain;
        }

        EncryptTail(data, blockCount * 4, remaining, modifiedKey);
    }

    /// <summary>就地解密（<see cref="Encrypt3"/> 的逆变换）。</summary>
    public static void Decrypt3(Span<byte> data, int key)
    {
        var blockCount = data.Length >> 2;
        var remaining = data.Length & 3;
        var modifiedKey = key ^ KeyXorConstant;

        if (blockCount > 0)
        {
            var firstBlockCipher = BinaryPrimitives.ReadInt32LittleEndian(data);
            var pastBlockPlain = modifiedKey ^ firstBlockCipher;
            BinaryPrimitives.WriteInt32LittleEndian(data, pastBlockPlain);
            for (var i = 1; i < blockCount; i++)
            {
                modifiedKey -= KeyStepConstant;
                var offset = i * 4;
                var currentBlockCipher = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                var currentBlockPlain = modifiedKey ^ currentBlockCipher ^ pastBlockPlain;
                BinaryPrimitives.WriteInt32LittleEndian(data[offset..], currentBlockPlain);
                pastBlockPlain = currentBlockPlain;
            }

            // 加密结束时 modifiedKey 变为最后一块明文，解密侧刚还原它，直接赋值。
            modifiedKey = pastBlockPlain;
        }

        EncryptTail(data, blockCount * 4, remaining, modifiedKey);
    }

    private static void EncryptTail(Span<byte> data, int start, int remaining, int modifiedKey)
    {
        for (var i = 0; i < remaining; i++)
        {
            var mask = (byte)(modifiedKey >> (i * 8));
            data[start + i] = (byte)(data[start + i] ^ mask);
        }
    }
}
