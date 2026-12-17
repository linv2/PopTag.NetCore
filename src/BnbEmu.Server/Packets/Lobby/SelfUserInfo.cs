using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 本机玩家信息条目（UserSimpleInfo 布局，op 72/81 复用同布局但不读尾字段）。
// Session 为角色名令牌；Grade 段位码；Level 等级；
// LevelIconEffect 勋章效果物品 item_id（官方默认 50，已穿戴 cat5 时为其 id）；
// Nameplate 名牌背景 IDDeco 序号（0 无）；GradeStep 段位背景样式号
// （cat28 GradeDeco 的 target_char_id，0 未穿戴）；ExpPercent 经验千分比 0..999；
// 其余 Unk* 官方恒 0、语义未确认（TODO 待逆向确认），保留原名与原宽度。
// 条件字段（feature 6/47）本客户端关闭，不可补发否则错位。
public sealed record SelfUserInfoEntry(
    byte[]? Session = null,
    int Unk32 = 0,
    int Grade = 0,
    int Unk56 = 0,
    int Unk68 = 0,
    int Unk80 = 0,
    int Level = 5,
    int LevelIconEffect = 50,
    int Nameplate = 0,
    int Unk256 = 0,
    int Unk260 = 0,
    int Unk272 = 0,
    int Unk284 = 0,
    int Unk312 = 0,
    int GradeStep = 0,
    int Unk320 = 0,
    int Unk364 = 0,
    int ExpPercent = 0,
    int Unk392 = 0)
{
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();

    public override string ToString() =>
        $"SelfUserInfoEntry {{ Session = <{Session.Length}B>, Level = {Level}, Grade = {Grade}, " +
        $"Nameplate = {Nameplate}, ExpPercent = {ExpPercent} }}";

    // 从玩家档案快照（名牌/经验由调用方按 AppearanceRules 算好传入；
    // 勋章效果与段位背景样式在此按已穿戴装备补齐，与 op72 列表条目一致）。
    public static SelfUserInfoEntry FromDomain(PlayerProfile profile, int nameplate = 0, int expPercent = 0) =>
        new(Session: SsdCodec.EncodeName(profile.CharName),
            Level: profile.Level,
            LevelIconEffect: AppearanceRules.LevelIconEffectItemId(profile),
            Nameplate: nameplate,
            GradeStep: AppearanceRules.GradeDecoStyle(profile),
            ExpPercent: expPercent);

    internal void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Session.Length);
        writer.WriteRawBytes(Session);
        writer.WriteByte(Unk32);
        writer.WriteByte(Grade);
        writer.WriteInt32(Unk56);
        writer.WriteByte(Unk68);
        writer.WriteInt32(Unk80);
        writer.WriteUInt16(Level);
        writer.WriteInt32(LevelIconEffect);
        writer.WriteInt32(Nameplate);
        writer.WriteInt32(Unk256);
        writer.WriteInt32(Unk260);
        writer.WriteByte(Unk272);
        writer.WriteInt32(Unk284);
        writer.WriteUInt16(Unk312);
        writer.WriteUInt16(GradeStep);
        writer.WriteUInt16(Unk320);
        writer.WriteUInt16(Unk364);
        writer.WriteInt32(ExpPercent);
        writer.WriteByte(Unk392);
    }
}

// S→C op 254：本机玩家自身信息/等级面板（进频道批次回应，54B）。
// E1(0) 表示无条目；否则 E1(1) + 条目字段。条目数即本机玩家数（1~2），本包只发一条。
public sealed record SelfUserInfoPacket(SelfUserInfoEntry? User = null) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        if (User is null)
        {
            writer.WriteByte(0);
        }
        else
        {
            writer.WriteByte(1);
            User.Write(ref writer);
        }
    }
}
