using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 频道在线用户条目：名令牌 + 等级等固定栏位（与 SelfUserInfoEntry 同布局的精简版）。
// MaxCount 写入等级图标特效位（抓包 50）；ListItemBg 名牌序号；Grade 段位；State2 段位子档位。
public sealed record SessionEntry(
    string Name,
    int Level,
    int MaxCount = 50,
    int ListItemBg = 0,
    int Grade = 0,
    int State2 = 0)
{
    internal void Write(ref PacketWriter writer)
    {
        var token = SsdCodec.EncodeName(Name);
        writer.WriteUInt16(token.Length);
        writer.WriteRawBytes(token);
        writer.WriteByte(0);
        writer.WriteByte(Grade);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteUInt16(Level);
        writer.WriteInt32(MaxCount);
        writer.WriteInt32(ListItemBg);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteUInt16(0);
        writer.WriteUInt16(State2);
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);
    }
}

// S→C op 72：频道在线用户列表（enter-channel.pcap seq=73）。
// E2(0) + E1(人数) + N×条目。默认抓包样本 8 人，重编码与原载荷逐字节一致。
public sealed record SessionListPacket(IReadOnlyList<SessionEntry>? Entries = null) : OutboundPacket
{
    public static readonly IReadOnlyList<SessionEntry> SampleEntries = new[]
    {
        new SessionEntry("Kuso", Level: 326, ListItemBg: 16),
        new SessionEntry("Lotso", Level: 317, ListItemBg: 17),
        new SessionEntry("Jacko", Level: 112),
        new SessionEntry("suan", Level: 87),
        new SessionEntry("Hello", Level: 69),
        new SessionEntry("Mirage", Level: 15, Grade: 1, State2: 1),
        new SessionEntry("Static", Level: 1),
        new SessionEntry("ffdf", Level: 1),
    };

    public IReadOnlyList<SessionEntry> Entries { get; init; } =
        Entries?.ToArray() ?? SampleEntries.ToArray();

    // 按真实在线玩家快照生成；无在线玩家回落抓包样本。
    public static SessionListPacket FromDomain(IEnumerable<PlayerProfile> onlinePlayers)
    {
        var live = onlinePlayers.Select(p => new SessionEntry(p.CharName, p.Level)).ToArray();
        return new SessionListPacket(live.Length == 0 ? SampleEntries : live);
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(0);
        writer.WriteByte(Entries.Count);
        foreach (var entry in Entries)
        {
            entry.Write(ref writer);
        }
    }
}
