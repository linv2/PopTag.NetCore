using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 13：各频道开关/状态（CChannelCache::MakeStatePacket，login.pcap sq=49）。
// 条目与 op 11 频道表一一对应；整包 = Encode4(块长) + SSD 块（无 Encode1Bool 开头），
// 块明文 = 块头 + [u16 频道数 LE] + N×([u16 LE State][u8 Enabled][u8 0] + 2B 零标记)。
public sealed record ChannelsStatePacket(IReadOnlyList<ChannelEntry> Entries) : OutboundPacket
{
    public IReadOnlyList<ChannelEntry> Entries { get; init; } = Entries.ToArray();

    // 从配置快照频道表（与 op 11 同源）。
    public static ChannelsStatePacket FromDomain(AppConfig config) =>
        new(ChannelCatalog.Entries(config.Network.ServerIp));

    public override void Write(ref PacketWriter writer)
    {
        var plain = PacketEncoding.BuildPlain(w =>
        {
            w.WriteUInt16LittleEndian(Entries.Count);
            foreach (var entry in Entries)
            {
                w.WriteUInt16LittleEndian(entry.State);
                w.WriteUInt8(entry.Enabled ? 1 : 0);
                w.WriteUInt8(0);
                w.WriteUInt8(0);
                w.WriteUInt8(0);
            }
        });
        var blob = PacketEncoding.SsdBlob(plain, compress: false);
        writer.WriteInt32(blob.Length);
        writer.WriteRawBytes(blob);
    }
}
