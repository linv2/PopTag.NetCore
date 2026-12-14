using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 首连推送序列附属包（start.pcap stream 0，banner 后服务端主动推送；名称为推测）。

// S→C op 193（sq=43）：包体仅 Encode1(0)。
public sealed record FirstSessionNotifyPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(0);
}

// S→C op 67（sq=49）：包体仅 Encode1(0)，紧跟 FirstInfoInit 之后。
public sealed record FirstInfoTailPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(0);
}
