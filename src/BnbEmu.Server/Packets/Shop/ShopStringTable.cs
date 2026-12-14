using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// 商城字串表条目。
public sealed record StringTableEntry(int Id, string Text);

// S→C op 204：商城字串表（stringtable.ini 缓存，回应 C→S op 278）。
// 包体 E4(块长)+SSD 块；流 = u16 条数 + N×(u32 Id + u32 串长 + 原文)。
// 目前只有空表样本，默认 0 条（校验和 0，客户端每次进商城重发 op 278，预期行为）。
public sealed record ShopStringTablePacket(IReadOnlyList<StringTableEntry>? Entries = null) : OutboundPacket
{
    private static readonly Lazy<byte[]> CacheBlockLazy = new(() => BuildBlock(Array.Empty<StringTableEntry>()));
    private static readonly Lazy<int> HashLazy = new(() => Adler32.ComputeSsdBlock(CacheBlockLazy.Value));

    // 空表缓存块与版本校验和（EnterShopStage 的 stringTableRev 同源）。
    public static byte[] CacheBlock => CacheBlockLazy.Value;
    public static int Hash => HashLazy.Value;

    public IReadOnlyList<StringTableEntry> Entries { get; init; } =
        Entries?.ToArray() ?? Array.Empty<StringTableEntry>();

    internal static byte[] BuildBlock(IReadOnlyList<StringTableEntry> entries)
    {
        if (entries.Count > 0xFFFF)
        {
            throw new ArgumentException($"StringTable 条数超出 u16 上限: {entries.Count}", nameof(entries));
        }

        var body = PacketEncoding.BuildPlain(w =>
        {
            w.WriteUInt16LittleEndian(entries.Count);
            foreach (var entry in entries)
            {
                var bytes = ServerConstants.Acp.GetBytes(entry.Text);
                w.WriteUInt32LittleEndian(entry.Id);
                w.WriteUInt32LittleEndian(bytes.Length);
                w.Write(bytes.AsSpan());
            }
        });
        return SsdCodec.BuildBlock(body);
    }

    public override void Write(ref PacketWriter writer)
    {
        var block = Entries.Count == 0 ? CacheBlock : BuildBlock(Entries);
        var wire = SsdCodec.Encode(block);
        writer.WriteInt32(wire.Length);
        writer.WriteRawBytes(wire);
    }
}
