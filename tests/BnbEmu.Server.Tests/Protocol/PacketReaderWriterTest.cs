using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Protocol;

/// <summary>字段编解码往返与宽容语义（DecodeStr/CipherStr/TokenStr/EncryptedStr、越界异常带 offset/opcode）。</summary>
public class PacketReaderWriterTest
{
    [Fact]
    public void PrimitiveFieldsRoundTrip()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteByte(200);
        writer.WriteBoolean(true);
        writer.WriteUInt16(40000);
        writer.WriteInt32(-123456);
        writer.WriteRawByte(0xAB);
        writer.WriteZero(3);

        var reader = new PacketReader(buffer.WrittenSpan, opcode: 7);
        Assert.Equal(200, reader.ReadByte());
        Assert.True(reader.ReadBoolean());
        Assert.Equal(40000, reader.ReadUInt16());
        Assert.Equal(-123456, reader.ReadInt32());
        Assert.Equal(0xAB, reader.ReadRawByte());
        reader.Skip(3);
        Assert.Equal(0, reader.Remaining);
    }

    [Fact]
    public void StringsRoundTripIncludingChinese()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteString("hello");
        writer.WriteCipherString("泡泡堂abc");
        writer.WriteTokenString("asf");
        writer.WriteString("");

        var reader = new PacketReader(buffer.WrittenSpan);
        Assert.Equal("hello", reader.ReadString());
        Assert.Equal("泡泡堂abc", reader.ReadCipherString());
        Assert.Equal("asf", reader.ReadTokenString());
        Assert.Equal("", reader.ReadString());
    }

    [Fact]
    public void TokenStringGoldenBytes()
    {
        // 实测 "asf" 令牌 = D6 08 3C（源 AGENTS.md 聊天回归）
        Assert.Equal(HexBytes.Parse("D6 08 3C"), SsdCodec.EncodeName("asf"));
        Assert.Equal("asf", SsdCodec.DecodeName(HexBytes.Parse("D6 08 3C")));
        // 明文 0 的尾部编码：a5 69 5a / a5 69 / 5a
        Assert.Equal(HexBytes.Parse("A5 69 5A"), SsdCodec.Encode(new byte[3]));
        Assert.Equal(HexBytes.Parse("A5 69"), SsdCodec.Encode(new byte[2]));
        Assert.Equal(HexBytes.Parse("5A"), SsdCodec.Encode(new byte[1]));
    }

    [Fact]
    public void EncryptedStringRoundTrip()
    {
        const int key = 12345;
        var plain = System.Text.Encoding.ASCII.GetBytes("secret-name");
        var cipher = plain.ToArray();
        SimpleStream.Encrypt3(cipher, key);

        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(cipher.Length);
        writer.WriteRawBytes(cipher);

        var reader = new PacketReader(buffer.WrittenSpan);
        Assert.Equal("secret-name", reader.ReadEncryptedString(key));
    }

    [Fact]
    public void CipherStringClampsDeclaredLength()
    {
        // 声明长度远超剩余（字段错位场景）：clamp 到剩余，不抛异常
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(22222);
        writer.WriteRawBytes(SsdCodec.EncodeName("ab"));

        var reader = new PacketReader(buffer.WrittenSpan);
        Assert.Equal("ab", reader.ReadCipherString());
    }

    [Fact]
    public void TokenStringTolerantOnTruncation()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(100);
        writer.WriteRawByte(0x00);

        var reader = new PacketReader(buffer.WrittenSpan);
        Assert.Equal("", reader.ReadTokenString());
    }

    [Fact]
    public void TruncatedReadThrowsProtocolExceptionWithOffsetAndOpcode()
    {
        var ex = Assert.Throws<ProtocolException>(() =>
        {
            var reader = new PacketReader(new byte[] { 0x00 }, opcode: 42);
            reader.ReadUInt16();
        });
        Assert.Equal(0, ex.Offset);
        Assert.Equal(42, ex.Opcode);
    }
}
