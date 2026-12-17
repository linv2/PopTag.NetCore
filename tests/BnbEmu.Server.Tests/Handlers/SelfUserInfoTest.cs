using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets.Lobby;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 SelfUserInfoTest 中 handler 相关用例：C→S op310 回自己资料 + 在线列表。
// （54B 包体黄金字节与名牌偏移属 Packets 测试。）
public sealed class SelfUserInfoTest
{
    [Fact]
    public void HandlerSendsSelfInfoAndSessionList()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(96001, "self_user");
        ctx.NewSession(96002, "other_user");

        new SelfUserInfoHandler(ctx.Game).Handle(session, new SelfUserInfoRequest());

        var self = Assert.IsType<SelfUserInfoPacket>(session.SentPackets[0]);
        Assert.NotNull(self.User);
        Assert.IsType<SessionListPacket>(session.SentPackets[1]);
    }

    // 列表中勋章效果：已穿戴 cat18 名牌/勋章（IDDeco）的玩家，op72 频道用户列表
    // 条目 ListItemBg 须带其 SkinId 序号，未穿戴为 0。此前真实条目只填名字+等级恒 0。
    [Fact]
    public void SessionListCarriesEquippedNameplateStyle()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(96003, "medal_user");
        var other = ctx.NewSession(96004, "plain_user");
        var def = ItemDefCatalog.DefaultItems.FirstOrDefault(
            d => d.Category == ItemCategory.IdDeco && d.SkinId > 0);
        Assert.NotNull(def);
        ctx.Players.PurchaseItem(session.PlayerId!.Value, def!.ItemId, price: 0);
        // 装扮大类 9 复合槽位 216（24×9+0）。
        ctx.Players.ApplyEquipChange(session.PlayerId.Value,
            [new EquipChangeEntry(216, def.ItemId)]);
        // 段位背景 cat28 一并穿戴，列表 State2 应带其样式号。
        var gradeDeco = ItemDefCatalog.DefaultItems.FirstOrDefault(
            d => d.Category == ItemCategory.GradeDeco && d.TargetCharId > 0);
        Assert.NotNull(gradeDeco);
        ctx.Players.PurchaseItem(session.PlayerId.Value, gradeDeco!.ItemId, price: 0);
        ctx.Players.ApplyEquipChange(session.PlayerId.Value,
            [new EquipChangeEntry(217, gradeDeco.ItemId)]);

        new SelfUserInfoHandler(ctx.Game).Handle(session, new SelfUserInfoRequest());

        var self = Assert.IsType<SelfUserInfoPacket>(session.SentPackets[0]);
        Assert.Equal(AppearanceRules.DefaultLevelIconEffectItemId, self.User!.LevelIconEffect);
        Assert.Equal(gradeDeco.TargetCharId, self.User.GradeStep);
        var list = Assert.IsType<SessionListPacket>(session.SentPackets[1]);
        var mine = Assert.Single(list.Entries, e => e.Name == "medal_user");
        Assert.Equal(def.SkinId, mine.ListItemBg);
        // 勋章效果物品 id：未穿戴 cat5 时为官方默认 50（填 0 客户端清空特效）。
        Assert.Equal(AppearanceRules.DefaultLevelIconEffectItemId, mine.MaxCount);
        Assert.Equal(gradeDeco.TargetCharId, mine.State2);
        var plain = Assert.Single(list.Entries, e => e.Name == "plain_user");
        Assert.Equal(0, plain.ListItemBg);
        Assert.Equal(0, plain.State2);
        // 官方默认勋章效果物品须有 op60 定义，否则客户端查不到定义特效不显示。
        var effectDef = ItemDefCatalog.Find(AppearanceRules.DefaultLevelIconEffectItemId);
        Assert.NotNull(effectDef);
        Assert.Equal(ItemCategory.LevelIconEffect, effectDef!.Category);
        _ = other;
    }
}
