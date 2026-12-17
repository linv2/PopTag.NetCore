using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// 他人立绘装扮背景槽条目：槽号 0..8 + 背景皮肤编号（cat 10 物品 SkinId）。
public sealed record AvatarDecoEntry(int Slot, int SkinId);

// S→C op 223：他人名片目标玩家本人纸娃娃装扮立绘（伴侣立绘是 op 224，未实现）。
// 触发链（客户端反汇编钉死）：op 66 → op 73 名片 InitData（0x5E2F9B）尾部发
// C→S op 288 令牌串（op 73 结构 +0x2C 目标玩家名，亦为立绘名字标签），服务端按目标名查人回本包；
// 客户端 CUserPageDialog::OnPacket 0x5E4A43 分发 op 223 → handler 0x5DD8E8
// （守卫标志每开一次名片只吃第一包）→ 解码 0x4D6E5B 初始化纸娃娃控件。
// 包内无目标标识，靠单例对话框隐式定位，不要抢在 op 73 前下发。
// 字段：E1 背景槽数 + 每条 E1 槽号(0..8，>8 客户端丢弃)+E2 背景皮肤编号；
// E2 进阶卡皮肤（有符号，未穿填 0）；E1 角色 id；
// E2 纸娃娃物品数 + 每条 E4 物品 id；E2 第二清单数 + 每条 E4 物品 id。
// 纸娃娃物品客户端按定义 SkinId（适用角色）与角色 id/基础角色比对过滤（0x4D6CE0），
// 第二清单用于判断是否显示基础角色形态；两清单填同一已穿戴集合（推断，最稳妥）。
// TODO 待逆向确认：第二清单与第一清单的官方填法差异。
public sealed record OtherUserAvatarPacket(
    IReadOnlyList<AvatarDecoEntry>? Decos = null,
    int AdvanceSkinId = 0,
    int BomberId = 0,
    IReadOnlyList<int>? AvatarItemIds = null,
    IReadOnlyList<int>? AvatarItemIds2 = null) : OutboundPacket
{
    public IReadOnlyList<AvatarDecoEntry> Decos { get; init; } =
        Decos?.ToArray() ?? Array.Empty<AvatarDecoEntry>();

    public IReadOnlyList<int> AvatarItemIds { get; init; } =
        AvatarItemIds?.ToArray() ?? Array.Empty<int>();

    public IReadOnlyList<int> AvatarItemIds2 { get; init; } =
        AvatarItemIds2?.ToArray() ?? Array.Empty<int>();

    // 从目标玩家档案构建：背景取装备大类 9 子槽 3..11 已穿戴 cat 10 物品的 SkinId
    // （与自己名片本地填充 0x5DEE4E 同序，槽号=子槽-3）；进阶卡取大类 6 子槽 0
    // 已穿戴物品 SkinId；纸娃娃取大类 5 已穿戴 cat 19 物品 id。
    // 未穿戴不编造：背景缺槽不发条目，进阶填 0，纸娃娃清单为空。
    public static OtherUserAvatarPacket FromDomain(PlayerProfile profile)
    {
        var equips = profile.Equips;
        var decos = new List<AvatarDecoEntry>();
        for (var sub = 3; sub <= 11; sub++)
        {
            var slot = 9 * InventoryRules.EquipSlotsPerGroup + sub;
            if (equips.TryGetValue(slot, out var itemId) &&
                ItemDefCatalog.Find(itemId) is { Category: ItemCategory.SlotDeco } def)
            {
                decos.Add(new AvatarDecoEntry(Slot: sub - 3, SkinId: def.SkinId));
            }
        }

        var advanceSkinId = 0;
        var advanceSlot = 6 * InventoryRules.EquipSlotsPerGroup;
        if (equips.TryGetValue(advanceSlot, out var advanceItemId) &&
            ItemDefCatalog.Find(advanceItemId) is { } advanceDef)
        {
            advanceSkinId = advanceDef.SkinId;
        }

        var avatarItemIds = equips
            .Where(e => e.Key / InventoryRules.EquipSlotsPerGroup == 5 &&
                        ItemDefCatalog.Find(e.Value)?.Category == ItemCategory.Avatar)
            .OrderBy(e => e.Key)
            .Select(e => e.Value)
            .ToArray();

        return new OtherUserAvatarPacket(
            Decos: decos,
            AdvanceSkinId: advanceSkinId,
            BomberId: Math.Clamp(profile.Bomber, 0, 31),
            AvatarItemIds: avatarItemIds,
            AvatarItemIds2: avatarItemIds);
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Decos.Count);
        foreach (var deco in Decos)
        {
            writer.WriteByte(deco.Slot);
            writer.WriteUInt16(deco.SkinId);
        }

        writer.WriteUInt16(AdvanceSkinId);
        writer.WriteByte(BomberId);
        writer.WriteUInt16(AvatarItemIds.Count);
        foreach (var itemId in AvatarItemIds)
        {
            writer.WriteInt32(itemId);
        }

        writer.WriteUInt16(AvatarItemIds2.Count);
        foreach (var itemId in AvatarItemIds2)
        {
            writer.WriteInt32(itemId);
        }
    }
}
