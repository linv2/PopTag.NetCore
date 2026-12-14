using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Services;

/// <summary>
/// 对照原 service/PlayerServiceTest.kt 移植其中服务层用例（构造注入实例替代全局单例）。
/// 原文件另有 5 个经 Handler/Netty 连线驱动的用例（频道与商城连线共享档案、
/// ChargeNxReq 发包、AskFirstInfo 回显 userId、BuyItemReq 余额同步、Slot 解析档案），
/// 依赖 Handlers/Networking/Game 模块的测试装配，归对应模块测试文件移植，
/// 本文件只覆盖 PlayerService 本身行为，避免跨模块重复造连线假体。
/// </summary>
public sealed class PlayerServiceTest
{
    private readonly InMemoryPlayerRepository _repo = new();
    private readonly PlayerService _players;

    public PlayerServiceTest()
    {
        _players = new PlayerService(_repo);
    }

    [Fact]
    public void SeededCaptureAccountsArePreserved()
    {
        var kcworms1 = _players.FindByUsername("kcworms1")!;
        Assert.NotNull(kcworms1);
        Assert.Equal(7215, kcworms1.UserId);
        Assert.Equal("ffdf", kcworms1.CharName);

        var kcworm1 = _players.FindByUsername("KCWORM1")!;
        Assert.NotNull(kcworm1);
        Assert.Equal(7307, kcworm1.UserId);
        Assert.Equal("kcworm1", kcworm1.CharName);
    }

    [Fact]
    public void LoginOrRegisterAllocatesDistinctStableIdsWithoutHashCodeCollisions()
    {
        var a = _players.LoginOrRegister("Alice");
        var b = _players.LoginOrRegister("Bob");
        Assert.NotEqual(a.UserId, b.UserId);
        Assert.Same(a, _players.LoginOrRegister("alice"));
        Assert.Equal(a.UserId, _players.ActiveProfile.UserId);
    }

    [Fact]
    public void ChargeCashCapsAtMaxCash()
    {
        var profile = _players.LoginOrRegister("cash_user");
        Assert.Equal(1000, _players.ChargeCash(profile.UserId, 1000));
        Assert.Equal(PlayerProfile.MaxCash, _players.ChargeCash(profile.UserId, PlayerProfile.MaxCash + 500));
    }

    [Fact]
    public void ChargeLucciCapsAtMaxLucci()
    {
        // 原用例后半段校验 ChargeNxReq 发包（op201/op122），归 Handlers.Shop 测试；
        // 此处保留服务层充值语义：每次充值同时加的金额由 handler 常量决定。
        const int chargeLucciAmount = 1_000_000;
        var profile = _players.LoginOrRegister("lucci_charger");
        Assert.Equal(
            PlayerProfile.DefaultLucci + chargeLucciAmount,
            _players.ChargeLucci(profile.UserId, chargeLucciAmount));
        Assert.Equal(
            PlayerProfile.MaxLucci,
            _players.ChargeLucci(profile.UserId, PlayerProfile.MaxLucci + 500));
    }

    [Fact]
    public void ApplyEquipChangeHandlesEquipAndUnequipAtomically()
    {
        var profile = _players.LoginOrRegister("equip_user");
        Assert.True(_players.BuyItem(profile.UserId, 710418));
        Assert.False(_players.BuyItem(profile.UserId, 710418));

        var equipRes = _players.ApplyEquipChange(
            profile.UserId,
            [new EquipChangeEntry(EquipSlot: 220, ItemId: 710418)]);
        Assert.True(equipRes.EquipChanged);
        Assert.True(equipRes.BagChanged);
        Assert.Equal(710418, profile.Equips[220]);
        Assert.DoesNotContain(profile.Items, i => i.ItemId == 710418);

        var unequipRes = _players.ApplyEquipChange(
            profile.UserId,
            [new EquipChangeEntry(EquipSlot.Bag, 710418)]);
        Assert.True(unequipRes.EquipChanged);
        Assert.True(unequipRes.BagChanged);
        Assert.False(profile.Equips.ContainsKey(220));
        Assert.Contains(profile.Items, i => i.ItemId == 710418);
    }

    [Fact]
    public void SettleMatchUpdatesRecordLucciExpAndLevel()
    {
        var profile = _players.LoginOrRegister("match_user");
        var initialLucci = profile.Lucci;
        var initialLevel = profile.Level;
        Assert.Equal(PlayerProfile.DefaultLucci, initialLucci);

        _players.SettleMatch(
            userId: profile.UserId,
            won: true,
            draw: false,
            expGained: 1250,
            lucciGained: 300);
        Assert.Equal(1, profile.Win);
        Assert.Equal(0, profile.Lose);
        Assert.Equal(0, profile.Draw);
        Assert.Equal(initialLevel + 1, profile.Level);
        Assert.Equal(250, profile.Exp);
        Assert.Equal(initialLucci + 300, profile.Lucci);
    }

    [Fact]
    public void CharacterRulesResolveMarid4ToLuxuryMarid10()
    {
        Assert.Equal(10, CharacterRules.ResolveEffectiveBomber(4));
        Assert.Equal(5, CharacterRules.ResolveEffectiveBomber(5));
        Assert.Equal("Marid", CharacterRules.BomberModelName(4));
        Assert.Equal("Marid", CharacterRules.BomberModelName(10));
    }

    [Fact]
    public void PurchaseCatalogItemDeductsLucciAndRejectsInsufficientBalanceOrDuplicate()
    {
        var profile = _players.LoginOrRegister("lucci_buyer");
        var bomb655 = ShopCatalogData.FindByOrigProdId(930000655)!;
        Assert.Equal(ShopCurrency.Lucci, bomb655.Currency);
        Assert.Equal(1_000_000, bomb655.Price);

        // 1. 首次购买成功扣款。
        var ok = _players.PurchaseCatalogItem(profile.UserId, bomb655);
        Assert.True(ok.Success);
        Assert.Equal(PlayerProfile.DefaultLucci - 1_000_000, profile.Lucci);
        Assert.Equal(1, profile.Items.Single(i => i.ItemId == bomb655.ItemId).Count);

        // 2. 非堆叠物品重复购买被拒且不重复扣款。
        var dup = _players.PurchaseCatalogItem(profile.UserId, bomb655);
        Assert.Equal(PurchaseStatus.AlreadyOwned, dup.Status);
        Assert.Equal(PlayerProfile.DefaultLucci - 1_000_000, profile.Lucci);

        // 3. 余额不足购买另一件高价 Lucci 物品失败。
        var pricey = ShopCatalogData.FindByOrigProdId(900300110)!; // CharDeco，price 500,000 Lucci
        var poor = _players.PurchaseCatalogItem(profile.UserId, pricey);
        Assert.Equal(PurchaseStatus.InsufficientLucci, poor.Status);
        Assert.Equal(PlayerProfile.DefaultLucci - 1_000_000, profile.Lucci);
        Assert.DoesNotContain(profile.Items, i => i.ItemId == pricey.ItemId);
    }

    [Fact]
    public void PurchaseCatalogItemDeductsCashStacksConsumablesAndEnforcesLimit()
    {
        var profile = _players.LoginOrRegister("cash_buyer");
        var speaker = ShopCatalogData.FindByOrigProdId(10008)!;
        var speakerBundle = ShopCatalogData.FindByOrigProdId(1000806)!;
        Assert.Equal(ShopCurrency.Cash, speaker.Currency);
        Assert.Equal(500, speaker.Price);
        Assert.Equal(2000, speakerBundle.Price);
        Assert.Equal(6, speakerBundle.Count);

        // 1. 没点券时失败。
        var noCash = _players.PurchaseCatalogItem(profile.UserId, speaker);
        Assert.Equal(PurchaseStatus.InsufficientCash, noCash.Status);
        Assert.Empty(profile.Items);

        // 2. 充值后购买单件 + 6 件套，验证扣点券与堆叠数量 1+6=7。
        _players.ChargeCash(profile.UserId, 5000);
        var res1 = _players.PurchaseCatalogItem(profile.UserId, speaker);
        Assert.True(res1.Success);
        Assert.Equal(4500, profile.Cash);
        Assert.Equal(1, res1.ItemCount);

        var res2 = _players.PurchaseCatalogItem(profile.UserId, speakerBundle);
        Assert.True(res2.Success);
        Assert.Equal(2500, profile.Cash);
        Assert.Equal(7, res2.ItemCount);
        Assert.Equal(7, profile.Items.Single(i => i.ItemId == 10008).Count);

        // 3. 超过堆叠上限被拒。
        var over = _players.PurchaseItem(
            userId: profile.UserId,
            itemId: 10008,
            count: InventoryRules.MaxStackCount,
            price: 0,
            currency: ShopCurrency.Cash,
            stackable: true);
        Assert.Equal(PurchaseStatus.AmountLimitExceeded, over.Status);
        Assert.Equal(7, profile.Items.Single(i => i.ItemId == 10008).Count);
    }

    [Fact]
    public void NewProfileInitializesStarterKitIntoUnifiedInventoryAndGatesMaridEvolution()
    {
        var profile = _players.LoginOrRegister("starter_user");
        Assert.Empty(profile.Items);
        Assert.Single(profile.Inventory);
        Assert.Equal(
            CharacterRules.MaridEvoCardItemId,
            profile.Equips[StarterKit.CharDecoCompositeSlot]);

        // 持有并装备 2082 进阶卡时 4 → 10；脱掉 2082 后回落 4。
        Assert.Equal(10, CharacterRules.ResolveEffectiveBomber(4, profile));
        _players.ApplyEquipChange(
            profile.UserId,
            [new EquipChangeEntry(EquipSlot.Bag, CharacterRules.MaridEvoCardItemId)]);
        Assert.False(profile.Equips.ContainsKey(StarterKit.CharDecoCompositeSlot));
        Assert.Contains(profile.Items, i => i.ItemId == CharacterRules.MaridEvoCardItemId);
        Assert.Equal(4, CharacterRules.ResolveEffectiveBomber(4, profile));

        // 切换角色更新 PlayerProfile.Bomber，不向库存塞入伪角色卡。
        _players.SelectBomber(profile.UserId, 5);
        Assert.Equal(5, profile.Bomber);
        Assert.Single(profile.Inventory);
    }

    [Fact]
    public void PurchaseItemRejectsUnknownPlayerAndUnsupportedCurrency()
    {
        Assert.Equal(
            PurchaseStatus.PlayerNotFound,
            _players.PurchaseItem(userId: 424242, itemId: 2008).Status);

        var profile = _players.LoginOrRegister("gcoupon_user");
        var result = _players.PurchaseItem(
            userId: profile.UserId,
            itemId: 2008,
            price: 100,
            currency: ShopCurrency.GCoupon);
        Assert.Equal(PurchaseStatus.UnsupportedCurrency, result.Status);
        Assert.Equal(PlayerProfile.DefaultLucci, profile.Lucci);
        Assert.DoesNotContain(profile.Items, i => i.ItemId == 2008);
    }

    [Fact]
    public void BindConnectionAndRegisterProfileShareSameInstance()
    {
        var bound = _players.BindConnection(7215, "ffdf");
        Assert.Same(bound, _players.FindByUserId(7215));
        Assert.Equal(bound.UserId, _players.ActiveProfile.UserId);

        var updated = new PlayerProfile(
            userId: bound.UserId,
            username: bound.Username,
            charName: "updated_name",
            lucci: 999_999);
        _players.RegisterProfile(updated);
        Assert.Same(updated, _players.FindByUserId(7215));
        Assert.Equal("updated_name", _players.FindByCharName("UPDATED_NAME")!.CharName);
    }
}
