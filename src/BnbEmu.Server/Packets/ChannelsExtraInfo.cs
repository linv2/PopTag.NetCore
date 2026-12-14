using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 频道分级（op 11 条目中名字+MaxCount 之后的 u8，客户端读入 CChannelCache+60，
// sub_4A6ADA 取出作「频道类型/分级」，也用于选 ChannelDesc%d 文案；当前人数来自 op 13）：
// 50..65、70 为排位/阶梯频道（进这类频道禁用练习模式等大厅功能，切勿当中性值）；
// 1 新手、2/84/70 推荐、80 推荐、0x80 双人、0 普通自由频道。
// 抓包 Town/SquareCompat 分级为 1 会把等级 1 玩家强制拉回 Beginner 页并覆写记住的页签，
// 模拟器只把这两条改成 0，其余保留抓包原值（Ranked 仍是 50）。
public static class ChannelGrade
{
    public const int Normal = 0;
    public const int Novice = 1;
    public const int Ladder = 50;
}

// 频道条目（op 11 块逐字节解出，每条 = 4 + 名长 + 27B）：
// Name 频道名；MaxCount 人数上限；ChannelGrade 分级（见 ChannelGrade）；
// MapNo 普通 0x0A/Town 0x78/Square 0x50，语义未钉死（TODO 待逆向确认）；
// Ip 频道服务器 IPv4（改动须与客户端 patch 同步）；SubMapNo 仅 Ranked=0x0A 语义未知（TODO）；
// BigMap 大地图标记（Town/Square）；State/Enabled 为 op 13 条目字段（State 语义未钉死，TODO）。
public sealed record ChannelEntry(
    string Name,
    int MaxCount,
    int ChannelGrade = ChannelGrade.Normal,
    int MapNo = 0x0A,
    string Ip = "127.0.0.1",
    int SubMapNo = 0,
    bool BigMap = false,
    int State = 0,
    bool Enabled = true)
{
    internal void WritePlain(ArrayBufferWriter<byte> writer)
    {
        writer.WriteSmartString(Name);
        writer.WriteUInt32LittleEndian(MaxCount);
        writer.WriteUInt8(ChannelGrade);
        writer.WriteUInt8(MapNo);
        writer.WriteIPv4(Ip);
        // 14B 恒定字段（抓包原样，语义未钉死；BigMap 位于第 10 字节）TODO 待逆向确认
        writer.WriteUInt8(0x01);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(SubMapNo);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0x01);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0xC7);
        writer.WriteUInt8(0x01);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(BigMap ? 1 : 0);
        writer.WriteUInt8(0x01);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0x00);
        // 条目尾 3B 标记：明文一律 0，线上形态由 SSD 变换统一产生
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0x00);
        writer.WriteUInt8(0x00);
    }
}

// 抓包频道表（login.pcap sq=46，5 频道）：op 11 除 Town/SquareCompat 分级字节外与原块逐字节一致；
// op 13 条目与本表一一对应，改频道清单两包同步生效。Ip 由配置注入（原 ServerConfig.current）。
public static class ChannelCatalog
{
    public static IReadOnlyList<ChannelEntry> Entries(string serverIp) => new[]
    {
        new ChannelEntry("PopTag-Forever", MaxCount: 150, Ip: serverIp, State: 88),
        new ChannelEntry("Ranked", MaxCount: 150, ChannelGrade: ChannelGrade.Ladder, Ip: serverIp, SubMapNo: 0x0A, State: 7),
        new ChannelEntry("Baby-Channel", MaxCount: 150, Ip: serverIp, State: 7),
        new ChannelEntry("Town", MaxCount: 200, MapNo: 0x78, Ip: serverIp, BigMap: true),
        new ChannelEntry("SquareCompat", MaxCount: 200, MapNo: 0x50, Ip: serverIp, BigMap: true),
    };
}

// S→C op 11：频道（服务器）列表（CCenterProcess::MakeChannelsExtraInfoPacket）。
// 整包 = Encode1Bool(true) + Encode4(块长) + SSD 块；块明文 = 块头 + [u16 频道数 LE] + N×条目。
public sealed record ChannelsExtraInfoPacket(IReadOnlyList<ChannelEntry> Entries) : OutboundPacket
{
    public IReadOnlyList<ChannelEntry> Entries { get; init; } = Entries.ToArray();

    // 从配置快照频道表（Ip 取 Network.ServerIp）。
    public static ChannelsExtraInfoPacket FromDomain(AppConfig config) =>
        new(ChannelCatalog.Entries(config.Network.ServerIp));

    public override void Write(ref PacketWriter writer)
    {
        var plain = PacketEncoding.BuildPlain(w =>
        {
            w.WriteUInt16LittleEndian(Entries.Count);
            foreach (var entry in Entries)
            {
                entry.WritePlain(w);
            }
        });
        var blob = PacketEncoding.SsdBlob(plain, compress: false);
        writer.WriteBoolean(true);
        writer.WriteInt32(blob.Length);
        writer.WriteRawBytes(blob);
    }
}
