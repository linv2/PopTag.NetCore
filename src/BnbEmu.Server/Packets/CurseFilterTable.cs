using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// filterstr.ssd 的一条敏感词条（客户端 CCurseFilter 条目）：只有 Word 参与大小写不敏感匹配；
// Group 0/1/2 对应三组词表数组（检查场景），某组为空该场景不屏蔽；
// Extra 客户端只存不读，语义未钉死（抓包 "Normal"，TODO 待确认），原样保留保逐字节一致。
public sealed record CurseFilterEntry(string Word, int Group = CurseFilterTablePacket.DefaultGroup, string Extra = "");

// S→C op 51：敏感词库（首连推送 #5，start.pcap sq=55；客户端处理 sub_6B976E）。
// 包体 = Encode1Bool(true) + Encode4(块长) + SSD 块（无结尾第二字节，与 op 1 双块不同）；
// 词条流 = u16 LE 条数 + N×(u8 Group + u32 串长 Word + u32 串长 Extra)。
// 抓包仅一条占位词 "Channel 1"/"Normal"，块 32B 未压缩；词表长时压缩分支客户端同样支持。
public sealed record CurseFilterTablePacket(IReadOnlyList<CurseFilterEntry>? Entries = null) : OutboundPacket
{
    public const int DefaultGroup = 0;

    // 抓包词表（加屏蔽词往这里加，块长自动跟随）。
    public static readonly IReadOnlyList<CurseFilterEntry> DefaultEntries = new[]
    {
        new CurseFilterEntry("Channel 1", DefaultGroup, "Normal"),
    };

    public IReadOnlyList<CurseFilterEntry> Entries { get; init; } =
        Entries?.ToArray() ?? DefaultEntries.ToArray();

    // 组装词条流明文（校验条数 u16 上限与分组范围 0..2，与原版 require 一致）。
    internal static byte[] BuildStream(IReadOnlyList<CurseFilterEntry> entries)
    {
        if (entries.Count > 0xFFFF)
        {
            throw new ArgumentException($"filterstr 词条数 {entries.Count} 超出 u16 上限", nameof(entries));
        }

        return PacketEncoding.BuildPlain(w =>
        {
            w.WriteUInt16LittleEndian(entries.Count);
            foreach (var entry in entries)
            {
                if (entry.Group is < 0 or > 2)
                {
                    throw new ArgumentException($"filterstr 分组 {entry.Group} 超出客户端数组范围 0..2", nameof(entries));
                }

                w.WriteUInt8(entry.Group);
                w.WriteSmartString(entry.Word);
                w.WriteSmartString(entry.Extra);
            }
        });
    }

    public override void Write(ref PacketWriter writer)
    {
        var block = PacketEncoding.SsdBlob(BuildStream(Entries));
        writer.WriteBoolean(true);
        writer.WriteInt32(block.Length);
        writer.WriteRawBytes(block);
    }
}
