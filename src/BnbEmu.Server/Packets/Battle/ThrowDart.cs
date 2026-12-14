using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 147：飞镖飞行视觉广播（处理 0x005496CE，仅动画；引爆仍走 op 138）。
// E1(Reserved 须 0) + E2(StartPixelX) + E2(StartPixelY) + E1(Direction 0左1上2右3下) + E2(RangePx)。
public sealed record ThrowDartPacket(
    int StartPixelX, int StartPixelY, int Direction, int RangePx, int Reserved = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Reserved & 0xFF);
        writer.WriteUInt16(StartPixelX);
        writer.WriteUInt16(StartPixelY);
        writer.WriteByte(Direction & 0xFF);
        writer.WriteUInt16(RangePx);
    }
}
