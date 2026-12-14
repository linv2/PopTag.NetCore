using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 293：进频道批次回应之一（enter-channel.pcap seq=76，3B），仅 E1(0)。
// TODO 语义未确认（C→S 293 为空载荷），保留原名待逆向。
public sealed record Unk293Packet : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(0);
}
