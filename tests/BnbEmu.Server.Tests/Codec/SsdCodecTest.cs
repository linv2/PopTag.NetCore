using BnbEmu.Server.Codec;
using Xunit;

namespace BnbEmu.Server.Tests.Codec;

/// <summary>SSD 块变换/组装、CRC/Adler 变体往返与已知值。</summary>
public class SsdCodecTest
{
    [Fact]
    public void EncodeDecodeRoundTripsAllLengths()
    {
        var random = new Random(42);
        for (var length = 0; length <= 65; length++)
        {
            var plain = new byte[length];
            random.NextBytes(plain);
            Assert.Equal(plain, SsdCodec.Decode(SsdCodec.Encode(plain)));
        }
    }

    [Fact]
    public void BlockBuildAndUnpackRoundTrip()
    {
        var small = new byte[] { 1, 2, 3 };
        var smallBlock = SsdCodec.BuildBlock(small);
        Assert.Equal(0x18, smallBlock[0]);
        Assert.Equal(0, smallBlock[5]); // 太小不压缩
        Assert.Equal(small, SsdCodec.UnpackBlock(smallBlock));
        Assert.Equal(Adler32.ComputeZero(smallBlock.AsSpan(6)), Adler32.ComputeSsdBlock(smallBlock));

        var large = new byte[4096];
        Array.Fill(large, (byte)0x5A);
        var largeBlock = SsdCodec.BuildBlock(large);
        Assert.Equal(1, largeBlock[5]); // 可压缩走压缩块
        Assert.Equal(large, SsdCodec.UnpackBlock(largeBlock));

        var uncompressed = SsdCodec.BuildBlock(large, compress: false);
        Assert.Equal(0, uncompressed[5]);
        Assert.Equal(large, SsdCodec.UnpackBlock(uncompressed));
    }

    [Fact]
    public void Crc8ZeroRemainderProperty()
    {
        // MTUDP 约定：整帧（含 CRC 字节）CRC8 余数为 0
        var data = new byte[] { 3, 0x00, 0x03 };
        var crc = Crc8.Update(0, data);
        Assert.Equal(0, Crc8.Update(0, [.. data, (byte)crc]));
    }

    [Fact]
    public void AdlerZeroVariantDiffersFromStandard()
    {
        var data = "123456789"u8;
        // 标准 Adler-32("123456789") = 0x091E01DE；零初值变体 a 少 1、b 少 len
        Assert.Equal(0x091E01DE, Adler32.ComputeStandard(data));
        Assert.Equal(unchecked((int)0x091501DD), Adler32.ComputeZero(data));
    }

    [Fact]
    public void Crc32MsbFirstVariantIsDeterministic()
    {
        var data = "123456789"u8;
        var crc = Crc32.Update(0, data);
        // MSB 优先、无反射、无末异或的已知值（与标准 CRC32 0xCBF43926 不同）
        Assert.NotEqual(unchecked((int)0xCBF43926), crc);
        Assert.Equal(crc, Crc32.Update(0, data));
        // 增量计算一致
        var incremental = Crc32.Update(Crc32.Update(0, data[..4]), data[4..]);
        Assert.Equal(crc, incremental);
    }
}
