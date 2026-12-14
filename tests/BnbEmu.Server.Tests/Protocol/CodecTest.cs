using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Protocol;

/// <summary>移植自原 netty/CodecTest.kt：banner 明文帧、加密帧 CRC8、C→S 解码、坏 CRC 断开、未注册包拒绝。</summary>
public class CodecTest
{
    /// <summary>测试用出站包（8B 包体，对应原 ChannelsGameState 默认体长）。</summary>
    private sealed record ChannelsGameStatePacket : OutboundPacket
    {
        public override void Write(ref PacketWriter writer)
        {
            writer.WriteByte(3);
            writer.WriteZero(7);
        }
    }

    private sealed record UnregisteredPacket : OutboundPacket
    {
        public override void Write(ref PacketWriter writer) => writer.WriteByte(1);
    }

    private static (GameContext Game, PacketRegistry Registry) CreateGame()
    {
        var table = OpcodeTable.FromMaps(
            new Dictionary<string, int> { ["ChannelsStateReq"] = 15 },
            new Dictionary<string, int> { ["ChannelsGameState"] = 14, ["ConnEstablished"] = 0 });
        var registry = new PacketRegistry(table);
        registry.RegisterSend<ChannelsGameStatePacket>();
        var game = new GameContext(new AppConfig(), new GameExecutor(), registry);
        return (game, registry);
    }

    [Fact]
    public void EncoderSendsPlaintextBannerFirstThenEncryptedCrc8Frames()
    {
        var (game, registry) = CreateGame();
        using var executor = game.Executor;
        var session = new TestClientSession(game, registry.GetSendOpcode);

        // 第 1 包（seq=40）：明文握手 banner = [0x00][len:2 BE=20][20B body]
        session.SendBanner(ServerConstants.Version);
        var expectedFrame = HexBytes.Parse(
            "00 00 14 00 00 12 00 12 00 00 00 00 01 00 00 00 00 00 00 37 00 00 00");
        Assert.Equal(expectedFrame, session.SentFrames[0]);

        // china banner 版本 63（双端口区分，精确相等比较）
        var chinaBanner = FrameCodec.EncodeBanner(ServerConstants.ChinaVersion);
        Assert.Equal(0x3F, chinaBanner[5]);
        Assert.Equal(0x3F, chinaBanner[7]);

        // 第 2 包（seq=43）：加密帧 6B 头 + CRC8
        session.Send(new ChannelsGameStatePacket());
        var frame = session.SentFrames[1];
        const int seq = 43;
        Assert.Equal((byte)(231 ^ (102 + seq)), frame[0]);
        Assert.Equal(0, frame[1]);
        var payloadLength = ((frame[2] << 24) | (frame[3] << 16) | (frame[4] << 8) | frame[5])
            ^ BufferManipulator.XorInt32;
        // 2B opcode(14) + 8B 包体 = 10B
        Assert.Equal(10, payloadLength);
        Assert.Equal(6 + payloadLength + 1, frame.Length);

        var payload = frame.AsSpan(6, payloadLength).ToArray();
        SimpleStream.Decrypt3(payload, seq);
        Assert.Equal((byte)Crc8.Update(seq, payload), frame[^1]);

        var reader = new PacketReader(payload);
        Assert.Equal(14, reader.ReadUInt16());
        Assert.Equal(3, reader.ReadByte());
    }

    [Fact]
    public void DecoderVerifiesHeaderCodeAndCrc8AndDecryptsClientFrame()
    {
        const int seq = 40;
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(15);
        writer.WriteByte(1);

        var frame = FrameCodec.EncodeClientFrame(buffer.WrittenSpan, seq, uid: 13);
        var status = FrameCodec.TryDecodeClientFrame(frame, seq, out var consumed, out var payload);
        Assert.Equal(FrameDecodeStatus.Decoded, status);
        Assert.Equal(frame.Length, consumed);

        var reader = new PacketReader(payload);
        Assert.Equal(15, reader.ReadUInt16());
        Assert.Equal(1, reader.ReadByte());
        Assert.Equal(0, reader.Remaining);
    }

    [Fact]
    public void DecoderRejectsInvalidCrc8AndHeaderCode()
    {
        const int seq = 40;
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(15);
        var frame = FrameCodec.EncodeClientFrame(buffer.WrittenSpan, seq);

        var badCrc = frame.ToArray();
        badCrc[^1] ^= 0xFF;
        Assert.Equal(
            FrameDecodeStatus.BadCrc,
            FrameCodec.TryDecodeClientFrame(badCrc, seq, out _, out _));

        var badHeader = frame.ToArray();
        badHeader[0] ^= 0xFF;
        Assert.Equal(
            FrameDecodeStatus.BadHeaderCode,
            FrameCodec.TryDecodeClientFrame(badHeader, seq, out _, out _));

        // 半帧等待更多数据，不消费
        Assert.Equal(
            FrameDecodeStatus.NeedMoreData,
            FrameCodec.TryDecodeClientFrame(frame.AsSpan(0, frame.Length - 1), seq, out var consumed, out _));
        Assert.Equal(0, consumed);
    }

    [Fact]
    public void EncoderRejectsUnregisteredPacketInsteadOfEmittingMinusOneOpcode()
    {
        var (game, registry) = CreateGame();
        using var executor = game.Executor;
        var session = new TestClientSession(game, registry.GetSendOpcode);
        session.SendBanner(ServerConstants.Version);
        Assert.Throws<InvalidOperationException>(() => session.Send(new UnregisteredPacket()));
    }

    [Fact]
    public void DispatcherIgnoresOutOfRangeOpcodeSafely()
    {
        var (game, registry) = CreateGame();
        using var executor = game.Executor;
        var dispatcher = new PacketDispatcher(registry);
        var session = new TestClientSession(game, registry.GetSendOpcode);

        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(65535);
        dispatcher.Dispatch(session, buffer.WrittenSpan);

        Assert.True(session.IsConnected);
        Assert.Equal(1, dispatcher.UnknownCount);
    }

    [Fact]
    public void OpcodeTableGetReceiveNameHandlesValidAndOutOfRange()
    {
        var table = OpcodeTable.FromMaps(
            new Dictionary<string, int> { ["ChannelsStateReq"] = 15 },
            new Dictionary<string, int>());
        Assert.Equal("ChannelsStateReq", table.GetReceiveName(15));
        Assert.Null(table.GetReceiveName(-1));
        Assert.Null(table.GetReceiveName(OpcodeTable.HandlerCapacity));
        Assert.Null(table.GetReceiveName(65535));
    }

    [Fact]
    public void OpcodeTableLoadsRealYamlFiles()
    {
        var table = OpcodeTable.LoadFromDataDirectory();
        Assert.Equal("ChannelsStateReq", table.GetReceiveName(15));
        Assert.True(table.TryGetSendOpcode("ConnEstablished", out var bannerOpcode));
        Assert.Equal(0, bannerOpcode);
        Assert.True(table.ReceiveByName.Count > 200);
        Assert.True(table.SendByName.Count > 100);
    }
}
