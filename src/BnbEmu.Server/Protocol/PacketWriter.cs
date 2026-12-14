using System.Buffers;
using System.Buffers.Binary;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Protocol;

/// <summary>
/// 出站包字段写入器（对应原 SendPacketBase 的 Encode1/2/4/Str/CipherStr/Buffer）。
/// encrypted=true（常规加密帧）时字段带混淆；encrypted=false 仅握手 banner 明文帧使用，
/// 此时数值按 BE 明文写、CipherStr 退化为明文字节（与原版一致）。
/// 底层缓冲由调用方持有（ArrayBufferWriter），本结构只负责写入与计数。
/// </summary>
public ref struct PacketWriter
{
    private readonly ArrayBufferWriter<byte> _buffer;
    private readonly bool _encrypted;

    public PacketWriter(ArrayBufferWriter<byte> buffer, bool encrypted = true)
    {
        _buffer = buffer;
        _encrypted = encrypted;
    }

    /// <summary>已写入字节数。</summary>
    public int WrittenCount => _buffer.WrittenCount;

    /// <summary>Encode1：1 字节（加密帧 ^0x5A）。</summary>
    public void WriteByte(int value)
    {
        var span = _buffer.GetSpan(1);
        span[0] = (byte)(_encrypted ? value ^ BufferManipulator.XorByte : value);
        _buffer.Advance(1);
    }

    /// <summary>Encode1Bool。</summary>
    public void WriteBoolean(bool value) => WriteByte(value ? 1 : 0);

    /// <summary>Encode2：BE16（加密帧 ^0xA569）。</summary>
    public void WriteUInt16(int value)
    {
        var span = _buffer.GetSpan(2);
        BinaryPrimitives.WriteUInt16BigEndian(
            span, (ushort)(_encrypted ? value ^ BufferManipulator.XorUInt16 : value));
        _buffer.Advance(2);
    }

    /// <summary>Encode4：BE32（加密帧 ^0x96CA5395）。</summary>
    public void WriteInt32(int value)
    {
        var span = _buffer.GetSpan(4);
        BinaryPrimitives.WriteInt32BigEndian(
            span, _encrypted ? value ^ BufferManipulator.XorInt32 : value);
        _buffer.Advance(4);
    }

    /// <summary>EncodeStr：Encode2 字节长 + MS936 明文字节。</summary>
    public void WriteString(string value)
    {
        var bytes = ServerConstants.Acp.GetBytes(value ?? "");
        WriteUInt16(bytes.Length);
        _buffer.Write(bytes);
    }

    /// <summary>EncodeCipherStr：Encode2 字节长 + 0x75daf0 令牌变换字节（明文帧退化为明文）。</summary>
    public void WriteCipherString(string value)
    {
        var bytes = ServerConstants.Acp.GetBytes(value ?? "");
        WriteUInt16(bytes.Length);
        _buffer.Write(_encrypted ? SsdCodec.Encode(bytes) : bytes);
    }

    /// <summary>令牌字符串：Encode2 字节长 + EncodeName 令牌（与 CipherStr 同变换，语义上用于名/聊天字段）。</summary>
    public void WriteTokenString(string value) => WriteCipherString(value);

    /// <summary>EncodeBuffer：原文节直写（blob/SSD 块/透传）。</summary>
    public void WriteRawBytes(ReadOnlySpan<byte> bytes) => _buffer.Write(bytes);

    /// <summary>写 1 字节原文（无混淆）。</summary>
    public void WriteRawByte(int value)
    {
        var span = _buffer.GetSpan(1);
        span[0] = (byte)value;
        _buffer.Advance(1);
    }

    /// <summary>EncodeBuffer(count)：写 count 个零字节（保留区）。</summary>
    public void WriteZero(int count)
    {
        var span = _buffer.GetSpan(count);
        span[..count].Clear();
        _buffer.Advance(count);
    }
}
