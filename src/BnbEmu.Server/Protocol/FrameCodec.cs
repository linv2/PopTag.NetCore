using System.Buffers;
using System.Buffers.Binary;
using BnbEmu.Server.Codec;

namespace BnbEmu.Server.Protocol;

/// <summary>C→S 帧解码结果。</summary>
public enum FrameDecodeStatus
{
    /// <summary>数据不足，等更多字节。</summary>
    NeedMoreData,

    /// <summary>成功解出一帧明文 payload。</summary>
    Decoded,

    /// <summary>headerCode 错误，断开连接（原版语义）。</summary>
    BadHeaderCode,

    /// <summary>CRC8 校验失败，断开连接（原版语义）。</summary>
    BadCrc,

    /// <summary>payload 长度非法（&lt;2B 装不下 opcode），断开连接。</summary>
    BadLength,
}

/// <summary>
/// EN 帧格式编解码（逐字节对照原 netty/Codec.kt，结论见源 AGENTS.md 协议逆向一节）：
/// seq 两方向各自独立计数，初始 40，步进 3，每连接重置。
/// S→C 握手 banner（占 seq=40）：[0x00][len:2 BE 明文][payload 明文]，无 hc/无 CRC/无加密/无 opcode；
/// S→C 加密（seq 从 43 起）：[hc][0x00][Encode4(len)][payload][CRC8]，hc = 231^(102+seq)；
/// C→S 加密（seq 从 40 起）：[hc][uid:2][len^0x69:1][payload][CRC8]，hc = 231^(192+seq)，
/// uid 每连接恒定、由客户端带入（LE16 ^0xA569），服务端只跳过不用。
/// payload 两方向同构：[Encode2(opcode)][字段...]；CRC8 算在明文 payload 上，key=seq&amp;0xFF；
/// 流加密 key 用完整 seq。
/// </summary>
public static class FrameCodec
{
    public const int InitialSeq = 40;
    public const int SeqDelta = 3;

    private const int HeaderType = 0;
    private const int HeaderCodeReceiveBase = 192;
    private const int HeaderCodeSendBase = 102;
    private const int HeaderCodeModifier = 231;
    private const int ReceiveHeaderLength = 4;
    private const int OpcodeLength = 2;
    private const int CrcLength = 1;

    /// <summary>C→S 最小帧长（头 4 + opcode 2 + CRC 1），不足此数不尝试解码（原版语义）。</summary>
    public const int MinimumReceiveLength = ReceiveHeaderLength + OpcodeLength + CrcLength;

    /// <summary>banner 包体长度（20B，抓包逐字节一致）。</summary>
    public const int BannerBodyLength = 20;

    /// <summary>
    /// 构建握手 banner 帧（原 packet/ConnEstablished.kt 的明文体 + Codec.kt 的明文头）。
    /// version：english=18、china=63，客户端对第二 u16 做精确相等比较。
    /// </summary>
    public static byte[] EncodeBanner(int version)
    {
        var body = new ArrayBufferWriter<byte>(BannerBodyLength);
        var writer = new PacketWriter(body, encrypted: false);
        writer.WriteByte(0);            // status / magic
        writer.WriteUInt16(version);    // minVersion
        writer.WriteUInt16(version);    // curVersion（客户端实际比较这一项）
        writer.WriteInt32(0);           // opcodeOffset
        writer.WriteBoolean(true);      // hasExtraOptions
        writer.WriteByte(0);            // reserved
        writer.WriteString("");         // extraConfigStr（空串占 2B 长度）
        writer.WriteInt32(55);          // ssdVersion（fxdynimginfo.ssd 版本号 0x37）
        writer.WriteBoolean(false);     // extraFlag / authOption
        writer.WriteUInt16(0);          // extraFeatureWord

        var frame = new byte[3 + body.WrittenCount];
        frame[0] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), (ushort)body.WrittenCount);
        body.WrittenSpan.CopyTo(frame.AsSpan(3));
        return frame;
    }

    /// <summary>把出站实体编码为一帧 S→C 加密帧（seq 由调用方按连接维护并步进）。</summary>
    public static byte[] EncodeServerFrame(OutboundPacket packet, int opcode, int seq)
    {
        var payloadBuffer = new ArrayBufferWriter<byte>(256);
        var writer = new PacketWriter(payloadBuffer);
        writer.WriteUInt16(opcode);
        packet.Write(ref writer);
        return EncodeServerPayload(payloadBuffer.WrittenSpan, seq);
    }

    /// <summary>把已组装的明文 payload（[Encode2(opcode)][字段...]）封装为 S→C 加密帧。</summary>
    public static byte[] EncodeServerPayload(ReadOnlySpan<byte> plainPayload, int seq)
    {
        const int headerLength = 6;
        var frame = new byte[headerLength + plainPayload.Length + CrcLength];
        var payload = frame.AsSpan(headerLength, plainPayload.Length);
        plainPayload.CopyTo(payload);

        // CRC8 按明文 payload 计算，必须在流加密之前。
        frame[^1] = (byte)Crc8.Update(seq, payload);

        frame[0] = (byte)((HeaderType + HeaderCodeModifier) ^ (HeaderCodeSendBase + seq));
        frame[1] = 0;
        BinaryPrimitives.WriteInt32BigEndian(
            frame.AsSpan(2), plainPayload.Length ^ BufferManipulator.XorInt32);
        SimpleStream.Encrypt3(payload, seq);
        return frame;
    }

    /// <summary>
    /// 从接收缓冲尝试解一帧 C→S。成功时 payload 为明文（已解密、已验 CRC），consumed 为本帧总长；
    /// 数据不足返回 NeedMoreData 且不消费；headerCode/CRC/长度错误返回对应状态，调用方应断开连接。
    /// </summary>
    public static FrameDecodeStatus TryDecodeClientFrame(
        ReadOnlySpan<byte> buffer, int receiveSeq, out int consumed, out byte[] payload)
    {
        consumed = 0;
        payload = [];
        if (buffer.Length < MinimumReceiveLength)
        {
            return FrameDecodeStatus.NeedMoreData;
        }

        var expectedHeaderCode = (byte)((HeaderType + HeaderCodeModifier) ^ (HeaderCodeReceiveBase + receiveSeq));
        if (buffer[0] != expectedHeaderCode)
        {
            return FrameDecodeStatus.BadHeaderCode;
        }

        // uid 2B 跳过不用；长度 1B ^0x69，故 payload 上限 255B（客户端帧格式固有约束）。
        var payloadLength = buffer[3] ^ 0x69;
        if (payloadLength < OpcodeLength)
        {
            return FrameDecodeStatus.BadLength;
        }

        var frameLength = ReceiveHeaderLength + payloadLength + CrcLength;
        if (buffer.Length < frameLength)
        {
            return FrameDecodeStatus.NeedMoreData;
        }

        payload = buffer.Slice(ReceiveHeaderLength, payloadLength).ToArray();
        SimpleStream.Decrypt3(payload, receiveSeq);
        var wireCrc = buffer[ReceiveHeaderLength + payloadLength];
        if (wireCrc != (byte)Crc8.Update(receiveSeq, payload))
        {
            payload = [];
            return FrameDecodeStatus.BadCrc;
        }

        consumed = frameLength;
        return FrameDecodeStatus.Decoded;
    }

    /// <summary>
    /// 构建一帧 C→S 加密帧（测试/回放工具用，服务端正常路径不发 C→S 帧）。
    /// uid 按抓包语义以 LE16 写 uid^0xA569。
    /// </summary>
    public static byte[] EncodeClientFrame(ReadOnlySpan<byte> plainPayload, int seq, int uid = 0)
    {
        if (plainPayload.Length > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(plainPayload), "C→S payload 上限 255B（1B 长度字段）");
        }

        var frame = new byte[ReceiveHeaderLength + plainPayload.Length + CrcLength];
        frame[0] = (byte)((HeaderType + HeaderCodeModifier) ^ (HeaderCodeReceiveBase + seq));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), (ushort)(uid ^ BufferManipulator.XorUInt16));
        frame[3] = (byte)(plainPayload.Length ^ 0x69);
        var payload = frame.AsSpan(ReceiveHeaderLength, plainPayload.Length);
        plainPayload.CopyTo(payload);
        frame[^1] = (byte)Crc8.Update(seq, payload);
        SimpleStream.Encrypt3(payload, seq);
        return frame;
    }
}
