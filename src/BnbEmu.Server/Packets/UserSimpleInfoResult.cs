using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 4 的 13B 变体：UserSimpleInfoReq（C→S op 64）的回应（enter-channel.pcap seq=82）。
// E1(0) E2(0) E1(0)×5 E2(0) E1(0)，数值全零，与 65B 版结构不同。
public sealed record UserSimpleInfoResultPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0);
        writer.WriteUInt16(0);
        for (var i = 0; i < 5; i++)
        {
            writer.WriteByte(0);
        }

        writer.WriteUInt16(0);
        writer.WriteByte(0);
    }
}
