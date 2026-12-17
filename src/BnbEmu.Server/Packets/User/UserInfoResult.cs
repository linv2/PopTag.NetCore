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
    public const int InShop = 11;
    public const int NoRoom = 0xFFFF;
}

// S→C op 73：玩家详细资料回应（PUserInfoResult::Decode 0x449F23 逐字段钉死）。
// ErrCode!=0 只发 E4(ErrCode)；成功带昵称/性别/介绍/生日/个人信息公开/战绩/经验千分比/
// 在线状态段/最近与排位战绩/装备清单/目标名/最喜爱/等级，其余保留字段填 0。
// 字符串走令牌编码。Presence/房间号/房间名/广场标记由调用方按目标真实会话状态填写：
// 离线=0，大厅/房间/对局=10（房间号哨兵为等待室、真实房号为房间内），商城=11。
// TODO 待逆向确认：协议未见「房间等待/对局中」的独立字段，两者统一显示 In room。
public sealed record UserInfoResultPacket(
    int ErrCode = 0,
    bool IsSelf = true,
    int SlotIndex = 0,
    string CharacterName = "",
    int Gender = 0,
    string Motto = "PopTag Forever!",
    // 介绍后紧跟生日 token（+0x168）与公开状态 byte（+0x164，0=私密非0=公开）；
    // 此前误命名为公会名/公会等级恒填空/0，故公开状态改了也不显示。
    // 公会名 token 仅 china nation 客户端读，english 客户端不读、不写。
    string Birthday = "",
    bool ProfilePublic = true,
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
    // 头像物品 id（+0x11C）：他人名片头像控件按此 id 查物品定义画图
    // （COtherUserPageDialog::InitData 0x5E33D9 → sub_5DE6E0 → sub_694982，
    // 查不到定义则清空头像）。填已穿戴纸娃娃（cat 19、大类 5 子槽 0）物品，
    // 与自己名片从本地库存 equip[5][0] 取图一致；未穿戴填 0 显示空白。
    int AvatarItemId = 0,
    string Favorite = "Bazzi",
    // +0x2C 目标玩家名（此前误命名 SweetieName 恒填空）：他人名片客户端
    // InitData 据此发 C→S op 288 回查 S→C op 223 本人装扮立绘，
    // 并作立绘名字标签；填空则立绘区恒空白。
    string TargetNameForAvatar = "",
    // 尾部情侣段（+0x1BC 情侣名/+0x1D4 情侣日期/+0x1D8 宣言A/+0x1F0 宣言B/+0x20C 单身状态）。
    string CoupleName = "",
    int CoupleDate = 0,
    string CoupleNotice = "",
    string CoupleMessage = "",
    int SoloState = 0,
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
        Gender: profile.Gender,
        Motto: profile.Motto,
        Birthday: profile.Birthday,
        ProfilePublic: profile.ProfilePublic,
        CoupleNotice: profile.CoupleNotice,
        CoupleMessage: profile.CoupleMessage,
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
        WriteToken(ref writer, Birthday);
        writer.WriteByte(ProfilePublic ? 1 : 0);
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
        WriteToken(ref writer, TargetNameForAvatar);
        WriteToken(ref writer, Favorite);
        writer.WriteInt32(Level);
        writer.WriteInt32(0); // +0x9C 保留
        writer.WriteInt32(AvatarItemId); // +0x11C 头像物品 id
        writer.WriteInt32(0); // +0x120 保留（与等级相加显示，语义未钉死 TODO）
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0); // +0x1B8 保留
        WriteToken(ref writer, CoupleName); // +0x1BC 情侣名
        writer.WriteInt32(CoupleDate); // +0x1D4 情侣日期
        WriteToken(ref writer, CoupleNotice); // +0x1D8 宣言A
        WriteToken(ref writer, CoupleMessage); // +0x1F0 宣言B
        writer.WriteByte(SoloState); // +0x20C 单身状态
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
