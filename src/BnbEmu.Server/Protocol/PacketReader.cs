using System.Buffers.Binary;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Protocol;

/// <summary>
/// 入站包字段读取器（对应原 ReceivedPacketBase 的 Decode1/2/4/Str/CipherStr/TokenStr/EncryptedStr）。
/// 字段混淆：1B ^0x5A、2B BE ^0xA569、4B BE ^0x96CA5395；字符串长度恒为 Encode2，内容 MS936。
/// 严格性：数值/明文串越界抛 <see cref="ProtocolException"/>（带 offset/opcode）；
/// 原版宽容语义（CipherStr 长度 clamp、TokenStr 越界回空串）按原 handler 行为在本层保留，
/// 其余截断宽容由实体 Parse 层按原代码决定（可用 <see cref="Remaining"/> 先行判断）。
/// </summary>
public ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public PacketReader(ReadOnlySpan<byte> data, int opcode = -1)
    {
        _data = data;
        _position = 0;
        Opcode = opcode;
    }

    /// <summary>本包 opcode（分发器读出后回填，异常定位用）。</summary>
    public int Opcode { get; set; }

    /// <summary>当前读指针偏移。</summary>
    public int Position => _position;

    /// <summary>剩余可读字节数。</summary>
    public int Remaining => _data.Length - _position;

    /// <summary>Decode1：1 字节 ^0x5A。</summary>
    public int ReadByte()
    {
        Ensure(1);
        return _data[_position++] ^ BufferManipulator.XorByte;
    }

    /// <summary>Decode1 的布尔形（非 0 为 true）。</summary>
    public bool ReadBoolean() => ReadByte() != 0;

    /// <summary>Decode2：BE16 ^0xA569，返回 0..65535。</summary>
    public int ReadUInt16()
    {
        Ensure(2);
        var value = BinaryPrimitives.ReadUInt16BigEndian(_data[_position..]) ^ BufferManipulator.XorUInt16;
        _position += 2;
        return value;
    }

    /// <summary>Decode4：BE32 ^0x96CA5395，有符号。</summary>
    public int ReadInt32()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadInt32BigEndian(_data[_position..]) ^ BufferManipulator.XorInt32;
        _position += 4;
        return value;
    }

    /// <summary>DecodeStr：Encode2 长度 + MS936 明文字节。长度越界抛协议异常。</summary>
    public string ReadString()
    {
        var length = ReadUInt16();
        Ensure(length);
        var value = ServerConstants.Acp.GetString(_data.Slice(_position, length));
        _position += length;
        return value;
    }

    /// <summary>
    /// DecodeCipherStr（0x75daf0 字符串加解密）：Encode2 长度后整段令牌变换。
    /// 声明长度 clamp 到实际剩余字节——畸形包/字段错位时最多读到乱码串，不越界掉线（原版语义）。
    /// </summary>
    public string ReadCipherString()
    {
        var declared = ReadUInt16();
        var length = Math.Clamp(declared, 0, Remaining);
        if (length <= 0)
        {
            return "";
        }

        var value = SsdCodec.DecodeName(_data.Slice(_position, length));
        _position += length;
        return value;
    }

    /// <summary>
    /// DecodeTokenStr：Encode2 长度 + 令牌字节（角色名/聊天文本/会话密钥）。
    /// 宽容语义同原版：剩余不足 2B 或声明长度不在 1..剩余 内时回空串（且已消费长度字段）。
    /// </summary>
    public string ReadTokenString()
    {
        var token = ReadTokenBytes();
        return token.Length > 0 ? SsdCodec.DecodeName(token) : "";
    }

    /// <summary>读取令牌原始字节（含越界防御），语义同 <see cref="ReadTokenString"/> 的长度处理。</summary>
    public byte[] ReadTokenBytes()
    {
        var length = Remaining >= 2 ? ReadUInt16() : 0;
        if (length < 1 || length > Remaining)
        {
            return [];
        }

        var token = _data.Slice(_position, length).ToArray();
        _position += length;
        return token;
    }

    /// <summary>DecodeEncryptedStr：Encode2 长度后以 key 做 simpleStreamDecrypt3 再按 MS936 解码。</summary>
    public string ReadEncryptedString(int key)
    {
        var length = ReadUInt16();
        Ensure(length);
        var bytes = _data.Slice(_position, length).ToArray();
        _position += length;
        SimpleStream.Decrypt3(bytes, key);
        return ServerConstants.Acp.GetString(bytes);
    }

    /// <summary>读 1 字节原文（无混淆）。</summary>
    public int ReadRawByte()
    {
        Ensure(1);
        return _data[_position++];
    }

    /// <summary>读一段原文节（blob/透传字段），返回拷贝。</summary>
    public byte[] ReadRawBytes(int count)
    {
        Ensure(count);
        var bytes = _data.Slice(_position, count).ToArray();
        _position += count;
        return bytes;
    }

    /// <summary>跳过指定字节数（保留/未知字段）。</summary>
    public void Skip(int count)
    {
        Ensure(count);
        _position += count;
    }

    private void Ensure(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new ProtocolException(
                $"包体截断: 需要 {count}B，剩余 {Remaining}B（offset={_position}, opcode={Opcode}）",
                _position, Opcode);
        }
    }
}
