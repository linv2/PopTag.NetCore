using BnbEmu.Server.Codec;
using BnbEmu.Server.Networking;
using Xunit;

namespace BnbEmu.Server.Tests.Networking;

/// <summary>移植自原 bot/BattleUdpCodecTest.kt，黄金字节/往返断言原样保留。</summary>
public class BattleUdpCodecTest
{
    [Fact]
    public void ProbeFrameRoundTripsAndSatisfiesMtudpCrc8ZeroRemainder()
    {
        var frame = BattleUdpCodec.EncodeProbeFrame(slotId: 3);
        Assert.Equal(4, frame.Length); // [len=3][0x00][0x03][crc8]
        Assert.Equal(3, frame[0]);
        Assert.Equal(0, Crc8.Update(0, frame));

        var decoded = BattleUdpCodec.DecodeDatagram(frame);
        Assert.Single(decoded);
        Assert.Equal(new BattleUdpCodec.DecodedPeerFrame.Probe(3), decoded[0]);
    }

    [Fact]
    public void MoveType0FrameRoundTripsBitPackedCoordinatesCheckByteAndSeq()
    {
        var frame = BattleUdpCodec.EncodeMoveFrame(
            slotId: 2, userId: 900_003, posX: 345, posY: 412, action: 22, seq: 129, sessionKey: 0x5A);
        // [len=11][0x01][slot=2][u16 0][check][u32le packed][seq][crc8] = 12 bytes
        Assert.Equal(12, frame.Length);
        Assert.Equal(11, frame[0]);
        Assert.Equal(0, Crc8.Update(0, frame));

        var decoded = BattleUdpCodec.DecodeDatagram(frame);
        var move = Assert.IsType<BattleUdpCodec.DecodedPeerFrame.Move>(Assert.Single(decoded));
        Assert.Equal(2, move.SenderSlot);
        Assert.Equal(BattleUdpCodec.InnerTypeMove, move.InnerType);
        Assert.Equal(BattleUdpCodec.ComputeCheckByte(0x5A, 900_003), move.Check);
        Assert.Equal(2, move.SlotId);
        Assert.Equal(345, move.PosX);
        Assert.Equal(412, move.PosY);
        Assert.Equal(22, move.Action);
        Assert.Equal(129, move.Seq);
    }

    [Fact]
    public void DecodeDatagramHandlesType3VelocityMovePacketAndChainedFrames()
    {
        var packed = BattleUdpCodec.PackPositionWord(slotId: 0, posX: 120, posY: 240, action: 20);
        var inner = new byte[BattleUdpCodec.MoveVelocityPacketLength];
        inner[0] = 0;
        inner[1] = (byte)BattleUdpCodec.InnerTypeMoveVelocity;
        inner[2] = (byte)BattleUdpCodec.ComputeCheckByte(0, 7215);
        inner[3] = (byte)packed;
        inner[4] = (byte)(packed >> 8);
        inner[5] = (byte)(packed >> 16);
        inner[6] = (byte)(packed >> 24);
        inner[25] = 42;

        var peerPayload = new byte[] { (byte)BattleUdpCodec.PeerTypeData, 0 }.Concat(inner).ToArray();
        var velocityFrame = BattleUdpCodec.WrapMtudpFrame(peerPayload);
        var probeFrame = BattleUdpCodec.EncodeProbeFrame(slotId: 0);

        var decoded = BattleUdpCodec.DecodeDatagram(probeFrame.Concat(velocityFrame).ToArray());
        Assert.Equal(2, decoded.Count);
        Assert.Equal(new BattleUdpCodec.DecodedPeerFrame.Probe(0), decoded[0]);
        var move = Assert.IsType<BattleUdpCodec.DecodedPeerFrame.Move>(decoded[1]);
        Assert.Equal(BattleUdpCodec.InnerTypeMoveVelocity, move.InnerType);
        Assert.Equal(0, move.SlotId);
        Assert.Equal(120, move.PosX);
        Assert.Equal(240, move.PosY);
        Assert.Equal(20, move.Action);
        Assert.Equal(42, move.Seq);
    }

    [Fact]
    public void CorruptedCrc8FrameStopsDecodingRemainingFrames()
    {
        var bad = BattleUdpCodec.EncodeProbeFrame(1);
        bad[^1] ^= 0xFF;
        var good = BattleUdpCodec.EncodeProbeFrame(2);
        Assert.Empty(BattleUdpCodec.DecodeDatagram(bad.Concat(good).ToArray()));
    }

    [Fact]
    public void HandshakeUserIdParsing()
    {
        // [len][opcode=0][0x01][userId BE u32]...[crc]
        var raw = new byte[] { 31, 0, 0x01, 0x00, 0x00, 0x27, 0x10, 0, 0 };
        Assert.Equal(10000, UdpHandshakeServer.ReadHandshakeUserId(raw));
        Assert.Equal(0, UdpHandshakeServer.ReadHandshakeUserId(new byte[] { 2, 0 }));
    }
}
