using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 148：瓦片水泡爆炸，包体 E1((IsSpecial<<6)|(SlotId&0xF)) + E1(X) + E1(Y)。
public sealed record TileBombExplodePacket(int SlotId, int X, int Y, bool IsSpecial = false) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte((IsSpecial ? 0x40 : 0) | (SlotId & 0x0F));
        writer.WriteByte(X);
        writer.WriteByte(Y);
    }
}
