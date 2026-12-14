using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 10：频道信息（CChannelCache::MakeInfoPacket）。原版仅写 Encode1Bool(false)，余下未实现。
// TODO 待逆向确认其余字段，现保持与原版逐字节一致（单字节 0）。
public sealed record ChannelsInfoPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteBoolean(false);
}
