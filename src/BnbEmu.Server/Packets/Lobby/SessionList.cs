using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 频道在线用户条目：名令牌 + 等级等固定栏位（与 SelfUserInfoEntry 同布局的精简版）。
// MaxCount 是勋章效果（等级图标特效）物品 item_id（官方默认 50，客户端
// 0x00694982 查定义后叠加 Level/Rotate+Twinkle，填 0 清空特效）；
// ListItemBg 名牌序号（cat18 IDDeco 的 SkinId，客户端按 IDDeco/IDDeco_C%03d
// 载入贴图画在名字底框，0 = 未穿戴）；Grade 段位档位（1..10，0 无段位）；
// State2 段位背景样式号（cat28 GradeDeco 的 target_char_id，0 = 未穿戴）。
public sealed record SessionEntry(
    string Name,
    int Level,
    int MaxCount = 50,
    int ListItemBg = 0,
    int Grade = 0,
    int State2 = 0)
{
    // 从玩家档案快照：勋章效果物品、名牌序号、段位背景样式均取已穿戴装备。
    // 此前真实条目只填名字+等级，外观字段恒 0/默认值，列表里勋章效果不生效。
    public static SessionEntry FromDomain(PlayerProfile profile) =>
        new(profile.CharName, profile.Level,
            MaxCount: AppearanceRules.LevelIconEffectItemId(profile),
            ListItemBg: AppearanceRules.NamePlateStyle(profile),
            State2: AppearanceRules.GradeDecoStyle(profile));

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
        var live = onlinePlayers.Select(SessionEntry.FromDomain).ToArray();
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
