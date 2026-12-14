using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// 资料页装备条目。
public sealed record UserEquipEntry(int ItemId, int Slot, int Param1 = 1, int Param2 = 0);

// 资料页在线状态取值（客户端渲染器 sub_5E7888）：0 未登录、10 在频道（频道名空退回未登录）、
// 11 商城、其他 ConnectedTo2；RoomIndex 哨兵 0xFFFF 为频道等待室。
public static class Presence
{
    public const int NotLoggedIn = 0;
    public const int InChannel = 10;
    public const int NoRoom = 0xFFFF;
}

// S→C op 73：玩家详细资料回应（PUserInfoResult::Decode 59 字段）。
// ErrCode!=0 只发 E4(ErrCode)；成功带昵称/性别/签名/公会/战绩/经验千分比（经验条只看它）/
// 在线状态段/最近与排位战绩/装备清单/伴侣名/最喜爱/等级，其余保留字段填 0。
// 字符串走令牌编码。约定：自己 Presence=在频道，他人=未登录。
public sealed record UserInfoResultPacket(
    int ErrCode = 0,
    bool IsSelf = true,
    int SlotIndex = 0,
    string CharacterName = "",
    int Gender = 0,
    string Motto = "PopTag Forever!",
    string GuildName = "",
    int GuildRank = 0,
    int Win = 0,
    int Draw = 0,
    int Lose = 0,
    int CurExp = 0,
    int MaxExp = 1000,
    int ExpPercent = 0,
    int RecentWin = 0,
    int RecentLose = 0,
    int RecentDraw = 0,
    int RankedWin = 0,
    int RankedDraw = 0,
    int RankedLose = 0,
    int Level = 5,
    string Favorite = "Bazzi",
    string SweetieName = "",
    IReadOnlyList<UserEquipEntry>? Equips = null,
    int PresenceState = Presence.NotLoggedIn,
    int ChannelIndex = 0,
    string ChannelName = "",
    int RoomIndex = Presence.NoRoom,
    string RoomName = "",
    bool InSquare = false) : OutboundPacket
{
    public IReadOnlyList<UserEquipEntry> Equips { get; init; } =
        Equips?.ToArray() ?? Array.Empty<UserEquipEntry>();

    // 从玩家档案快照（自己默认在频道状态，频道名由调用方给）。
    public static UserInfoResultPacket FromDomain(
        PlayerProfile profile,
        bool isSelf = true,
        string channelName = "",
        IReadOnlyList<UserEquipEntry>? equips = null) => new(
        IsSelf: isSelf,
        CharacterName: profile.CharName,
        Motto: profile.Motto,
        Win: profile.Win,
        Draw: profile.Draw,
        Lose: profile.Lose,
        CurExp: profile.Exp,
        ExpPercent: AppearanceRules.ExpPercent(profile),
        RecentWin: profile.Win,
        RecentLose: profile.Lose,
        RecentDraw: profile.Draw,
        Level: profile.Level,
        Favorite: profile.Favorite,
        Equips: equips,
        PresenceState: isSelf ? Presence.InChannel : Presence.NotLoggedIn,
        ChannelName: channelName);

    private static void WriteToken(ref PacketWriter writer, string value)
    {
        if (value.Length == 0)
        {
            writer.WriteUInt16(0);
        }
        else
        {
            var token = SsdCodec.EncodeName(value);
            writer.WriteUInt16(token.Length);
            writer.WriteRawBytes(token);
        }
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(ErrCode);
        if (ErrCode != 0)
        {
            return;
        }

        writer.WriteInt32(IsSelf ? 1 : 0);
        if (IsSelf)
        {
            writer.WriteByte(SlotIndex);
        }

        WriteToken(ref writer, CharacterName);
        writer.WriteByte(Gender);
        WriteToken(ref writer, Motto);
        WriteToken(ref writer, GuildName);
        writer.WriteByte(GuildRank);
        writer.WriteInt32(Win);
        writer.WriteInt32(Draw);
        writer.WriteInt32(Lose);
        writer.WriteInt32(CurExp);
        writer.WriteInt32(MaxExp);
        writer.WriteInt32(ExpPercent);
        writer.WriteByte(PresenceState);
        writer.WriteInt32(ChannelIndex);
        WriteToken(ref writer, ChannelName);
        writer.WriteUInt16(RoomIndex);
        WriteToken(ref writer, RoomName);
        writer.WriteInt32(InSquare ? 1 : 0);
        writer.WriteByte(Math.Clamp(RecentWin, 0, 255));
        writer.WriteByte(Math.Clamp(RecentLose, 0, 255));
        writer.WriteByte(Math.Clamp(RecentDraw, 0, 255));
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(RankedWin);
        writer.WriteInt32(RankedDraw);
        writer.WriteInt32(RankedLose);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteInt32(Equips.Count);
        foreach (var equip in Equips)
        {
            writer.WriteInt32(equip.ItemId);
            writer.WriteByte(equip.Slot);
            writer.WriteInt32(equip.Param1);
            writer.WriteInt32(equip.Param2);
        }

        writer.WriteInt32(0);
        writer.WriteInt32(0);
        WriteToken(ref writer, "");
        writer.WriteUInt16(0);
        WriteToken(ref writer, SweetieName);
        WriteToken(ref writer, Favorite);
        writer.WriteInt32(Level);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        WriteToken(ref writer, "");
        writer.WriteInt32(0);
        WriteToken(ref writer, "");
        WriteToken(ref writer, "");
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteInt32(0); // medalsCount
        WriteToken(ref writer, "");
        for (var i = 0; i < 4; i++)
        {
            writer.WriteInt32(0); // 16B 安全缓冲区
        }
    }
}
