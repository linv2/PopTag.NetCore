using BnbEmu.Server.Codec;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// 装扮三段清单条目：背景 (Idx,Value)，特效/纸娃娃 (SkinId,TargetCharId,Param)。
public sealed record DecorationEntry(int Idx, int Value);

public sealed record AccessoryTriple(int SkinId, int TargetCharId, int Param);

// CSlotAccessoryPacket 三段装扮清单（客户端收到 op 100 先清空该槽全部装扮再凭清单重建，
// 三段全 0 不是「没装扮」而是命令脱掉全部）。顺序须与客户端 sub_44A856 读取序严格一致：
// Decorations 背景/旗帜（cat 10）、Effects 角色特效（cat 12）、
// MotionBlurType 幻影（255 未装备）、MotionBlurPlus 进阶幻影、
// BombSkin 水泡皮肤编号（cat 14 只认此字段，恒 0 会覆写默认水泡）、Avatars 纸娃娃（cat 19）。
public sealed record SlotAccessories(
    IReadOnlyList<DecorationEntry>? Decorations = null,
    IReadOnlyList<AccessoryTriple>? Effects = null,
    IReadOnlyList<AccessoryTriple>? Avatars = null,
    int BombSkin = 0,
    int MotionBlurType = 255,
    int MotionBlurPlus = 0)
{
    public IReadOnlyList<DecorationEntry> Decorations { get; init; } =
        Decorations?.ToArray() ?? Array.Empty<DecorationEntry>();

    public IReadOnlyList<AccessoryTriple> Effects { get; init; } =
        Effects?.ToArray() ?? Array.Empty<AccessoryTriple>();

    public IReadOnlyList<AccessoryTriple> Avatars { get; init; } =
        Avatars?.ToArray() ?? Array.Empty<AccessoryTriple>();

    public bool IsEmpty =>
        Decorations.Count == 0 && Effects.Count == 0 && Avatars.Count == 0
        && BombSkin == 0 && MotionBlurType == 255 && MotionBlurPlus == 0;

    // 把装备槽（复合槽位→itemId）转成装扮清单：分类以 ItemDef 为准，按复合槽位排序保确定性。
    public static SlotAccessories FromEquips(
        IReadOnlyDictionary<int, int> equips,
        Func<int, ItemDefEntry?>? findItem = null)
    {
        findItem ??= ItemDefCatalog.Find;
        var decorations = new List<DecorationEntry>();
        var effects = new List<AccessoryTriple>();
        var avatars = new List<AccessoryTriple>();
        var bombSkin = 0;
        var motionBlurType = 255;
        var motionBlurPlus = 0;

        foreach (var (compositeSlot, itemId) in equips.OrderBy(entry => entry.Key))
        {
            if (itemId == 0 || compositeSlot == EquipSlot.Bag)
            {
                continue;
            }

            var def = findItem(itemId);
            if (def is null)
            {
                continue;
            }

            switch (def.Category)
            {
                case ItemCategory.SlotDeco:
                    if (def.TargetCharId is >= 0 and <= 8 && def.SkinId is >= 0 and <= 0xFFFF)
                    {
                        decorations.Add(new DecorationEntry(def.TargetCharId, def.SkinId));
                    }

                    break;
                case ItemCategory.CharDeco:
                    if ((uint)(def.SkinId + 2) <= 9u && (uint)def.TargetCharId <= 8u && def.Param >= 0)
                    {
                        effects.Add(new AccessoryTriple(def.SkinId, def.TargetCharId, def.Param));
                    }

                    if (motionBlurType == 255 && def.Name == "Item/MotionBlur"
                        && (def.Param == 0 || def.Param is >= 2 and <= 6))
                    {
                        motionBlurType = def.Param;
                    }

                    break;
                case ItemCategory.AdvanceBlur:
                    if (def.Name == "Item/AdvMotionBlur" && def.TargetCharId == 8 && def.Param == 1)
                    {
                        motionBlurPlus = 1;
                    }

                    break;
                case ItemCategory.Bomb:
                    if (bombSkin == 0 && def.Param > 0)
                    {
                        bombSkin = def.Param;
                    }

                    break;
                case ItemCategory.Avatar:
                    if (def.TargetCharId is >= 0 and <= 11 && def.Param > 0)
                    {
                        avatars.Add(new AccessoryTriple(def.SkinId, def.TargetCharId, def.Param));
                    }

                    break;
            }
        }

        return new SlotAccessories(decorations, effects, avatars, bombSkin, motionBlurType, motionBlurPlus);
    }
}

// S→C op 100：槽位玩家完整资料（MakeSetPlayerPacket，78B/开局版 77B）。
// 结构：E1(SlotId)+E4(UserId)+E1(flag16)+E1(0)+E1(0)+E1(0)+[非开局 E1(EnterEffectId)]
// + 3B 槽位元数据 + E2 名长+名令牌 + CUser 固定栏位（含 Level/NamePlateStyle）
// + 尾 6B + 装扮三段清单。IsStart 时 flag16=0 无进场特效且 SlotState 补 Ready 保留房主位
// （局内 bit1 是地图脚本控制权，清掉炮台哑火）。
public sealed record SetPlayerPacket(
    int SlotId = 0,
    int UserId = 0,
    byte[]? Session = null,
    int Level = 5,
    bool IsStart = false,
    int SlotState = SlotFlag.Chief | SlotFlag.Ready,
    int SlotBomber = (int)CharacterType.Boz,
    int SlotColor = 0,
    int NamePlateStyle = 0,
    int LevelIconEffect = AppearanceRules.DefaultLevelIconEffectItemId,
    int GradeDecoStyle = AppearanceRules.NoGradeDecoStyle,
    int EnterEffectId = AppearanceRules.NoFanfareStyle,
    SlotAccessories? Accessories = null) : OutboundPacket
{
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();
    public SlotAccessories Accessories { get; init; } = Accessories ?? new SlotAccessories();

    // 从领域状态快照：slot 为真实房间槽位元数据（null 走兼容基准房主+准备/宝宝/0 色），
    // player 提供等级/账号/名令牌/装备（名牌与进场特效按 AppearanceRules 算）。
    public static SetPlayerPacket FromDomain(
        int slotId = 0,
        SlotMeta? slot = null,
        PlayerProfile? player = null,
        bool isStart = false)
    {
        var equips = player?.Equips ?? new Dictionary<int, int>();
        var slotState = isStart
            ? (slot?.State ?? 0) | SlotFlag.Ready
            : slot?.State ?? (SlotFlag.Chief | SlotFlag.Ready);
        return new SetPlayerPacket(
            SlotId: slotId,
            UserId: player?.UserId ?? 0,
            Session: player is null ? Array.Empty<byte>() : SsdCodec.EncodeName(player.CharName),
            Level: player?.Level ?? 5,
            IsStart: isStart,
            SlotState: slotState,
            SlotBomber: slot?.Bomber ?? (int)CharacterType.Boz,
            SlotColor: slot?.Color ?? 0,
            NamePlateStyle: AppearanceRules.NamePlateStyle(equips),
            LevelIconEffect: AppearanceRules.LevelIconEffectItemId(equips),
            GradeDecoStyle: AppearanceRules.GradeDecoStyle(equips),
            EnterEffectId: AppearanceRules.FanfareStyle(equips),
            Accessories: SlotAccessories.FromEquips(equips));
    }

    public override string ToString() =>
        $"SetPlayerPacket {{ SlotId = {SlotId}, UserId = {UserId}, Session = <{Session.Length}B>, " +
        $"Level = {Level}, IsStart = {IsStart}, SlotState = {SlotState}, SlotBomber = {SlotBomber}, " +
        $"SlotColor = {SlotColor}, NamePlateStyle = {NamePlateStyle}, EnterEffectId = {EnterEffectId} }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId);
        writer.WriteInt32(UserId);
        writer.WriteByte(IsStart ? 0 : 1);
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteByte(0);
        if (!IsStart)
        {
            writer.WriteByte(EnterEffectId);
        }

        new SlotMeta(SlotState, SlotBomber, SlotColor).WriteEncoded(ref writer);

        writer.WriteUInt16(Session.Length);
        writer.WriteRawBytes(Session);
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteUInt16(Level);
        // 勋章效果物品 item_id（与 op72/op254 同字段；此前写 0，客户端清空
        // Rotate/Twinkle 特效，房间列表里勋章效果不生效）。
        writer.WriteInt32(LevelIconEffect);
        writer.WriteInt32(NamePlateStyle);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(0);
        writer.WriteInt32(0);
        writer.WriteUInt16(0);
        writer.WriteUInt16(GradeDecoStyle);
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);

        writer.WriteInt32(0);
        writer.WriteByte(8);
        writer.WriteByte(0);

        var acc = Accessories;
        writer.WriteUInt16(0);
        writer.WriteByte(acc.Decorations.Count);
        foreach (var decoration in acc.Decorations)
        {
            writer.WriteByte(decoration.Idx);
            writer.WriteUInt16(decoration.Value);
        }

        writer.WriteByte(acc.Effects.Count);
        foreach (var effect in acc.Effects)
        {
            writer.WriteInt32(effect.SkinId);
            writer.WriteInt32(effect.TargetCharId);
            writer.WriteInt32(effect.Param);
        }

        writer.WriteByte(acc.MotionBlurType);
        writer.WriteByte(acc.MotionBlurPlus);
        writer.WriteInt32(acc.BombSkin);
        writer.WriteByte(acc.Avatars.Count);
        foreach (var avatar in acc.Avatars)
        {
            writer.WriteInt32(avatar.SkinId);
            writer.WriteInt32(avatar.TargetCharId);
            writer.WriteInt32(avatar.Param);
        }
    }
}
