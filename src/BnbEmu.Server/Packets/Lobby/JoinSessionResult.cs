using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 大厅名册条目：角色名 + 账号数值（passport 0x2E 同值）。
public sealed record RosterEntry(string Name, int AccountId)
{
    internal void Write(ref PacketWriter writer, int slot)
    {
        var token = SsdCodec.EncodeName(Name);
        writer.WriteByte(slot);
        writer.WriteInt32(AccountId);
        writer.WriteUInt16(token.Length);
        writer.WriteRawBytes(token);
    }
}

// S→C op 81：大厅名册（enter-channel.pcap seq=151，101B）。
// E4(人数) + N×(E1 槽位序 + E4 账号数值 + E2 名长 + 名令牌)；
// 与 op 72 同玩家集合但结构不同。进频道握手末尾跟 [81,72]，大厅期周期重发由调用方调度。
public sealed record JoinSessionResultPacket(IReadOnlyList<RosterEntry> Entries) : OutboundPacket
{
    // 示例同频玩家占位（槽 6 由 RosterFor 替换为真实玩家；传 7215/ffdf 时与抓包逐字节一致）。
    private static readonly IReadOnlyList<RosterEntry> SampleRoster = new[]
    {
        new RosterEntry("Static", 6911),
        new RosterEntry("Mirage", 6600),
        new RosterEntry("Lotso", 3966),
        new RosterEntry("Kuso", 3968),
        new RosterEntry("Jacko", 3205),
        new RosterEntry("Hello", 119),
        new RosterEntry("", 0),
        new RosterEntry("suan", 5352),
    };

    public IReadOnlyList<RosterEntry> Entries { get; init; } = Entries.ToArray();

    // 为指定玩家构建名册：保留示例同频玩家，槽 6 替换为真实角色名与 userId。
    public static IReadOnlyList<RosterEntry> RosterFor(string charName, int userId) =>
        SampleRoster.Select((entry, idx) => idx == 6 ? new RosterEntry(charName, userId) : entry).ToArray();

    // 按真实大厅在线玩家快照生成名册：本人一定在内（不在列表时补上），截断 8 条；
    // 无在线玩家时回落抓包样本名册，保持回放逐字节行为。
    public static JoinSessionResultPacket FromDomain(
        IEnumerable<PlayerProfile> lobbyPlayers, string selfName, int selfUserId)
    {
        var live = lobbyPlayers.Select(p => new RosterEntry(p.CharName, p.UserId)).ToList();
        if (live.All(e => e.AccountId != selfUserId))
        {
            live.Add(new RosterEntry(selfName, selfUserId));
        }

        var entries = live.Take(8).ToArray();
        return new JoinSessionResultPacket(
            entries.Length == 0 ? RosterFor(selfName, selfUserId) : entries);
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(Entries.Count);
        for (var i = 0; i < Entries.Count; i++)
        {
            Entries[i].Write(ref writer, i);
        }
    }
}
