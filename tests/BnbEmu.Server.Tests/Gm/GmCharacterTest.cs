using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Gm;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Gm;

/// <summary>
/// GM 二期人物/插槽/背包服务级测试（内存仓储+假物品定义，不开真实监听）。
/// </summary>
public sealed class GmCharacterTest
{
    private readonly InMemoryPlayerRepository _repo = new();
    private readonly GmService _gm;
    private readonly List<string> _syncs = [];

    public GmCharacterTest()
    {
        var players = new PlayerService(_repo);
        _repo.Save(new PlayerProfile(
            userId: 20001, username: "gmtest", charName: "测试员",
            level: 5, lucci: 100, cash: 50,
            inventory:
            [
                new UserItemEntry(ItemId: 2008, Count: 2),
                new UserItemEntry(ItemId: 2082, Count: 1, EquipSlot: 148),
                new UserItemEntry(ItemId: 10008, Count: 5),
            ]));
        _gm = new GmService(
            players,
            hooks: new GmOnlineHooks
            {
                SyncCash = _ => { _syncs.Add("cash"); return true; },
                SyncCharacter = _ => { _syncs.Add("character"); return true; },
                SyncInventory = _ => { _syncs.Add("inventory"); return true; },
            },
            itemDefsLoader: () =>
            [
                new ItemDefEntry(ItemId: 2008, Category: 14, Name: "水泡皮肤", Desc: "测试"),
                new ItemDefEntry(ItemId: 2082, Category: 16, Name: "蓝妹妹进阶卡"),
                new ItemDefEntry(ItemId: 10008, Category: 15, Name: "喇叭"),
            ]);
    }

    [Fact]
    public void SetCashClampsAndSyncs()
    {
        var result = _gm.SetCash("gmtest", 9_999_999);
        Assert.Equal(PlayerProfile.MaxCash, result["cash"]);
        Assert.Equal(PlayerProfile.MaxCash, _repo.FindByUsername("gmtest")!.Cash);
        Assert.Contains("cash", _syncs);
    }

    [Fact]
    public void SetCharacterValidatesAndSyncs()
    {
        var result = _gm.SetCharacter("gmtest", 10);
        Assert.Equal(10, result["bomber"]);
        Assert.Equal("蓝妹妹", result["bomberName"]);
        Assert.Contains("character", _syncs);
        Assert.Throws<ArgumentException>(() => _gm.SetCharacter("gmtest", 99));
    }

    [Fact]
    public void EquipUnequipRoundTripWithConflict()
    {
        // 水泡皮肤 cat14 → 大类10，建议槽位 249（子槽9）。
        var equipped = _gm.EquipItem("gmtest", 2008, equipSlot: null);
        Assert.Equal(249, equipped["equipSlot"]);
        Assert.True(_repo.FindByUsername("gmtest")!.HasEquippedItem(2008));

        _gm.UnequipItem("gmtest", 2008);
        Assert.False(_repo.FindByUsername("gmtest")!.HasEquippedItem(2008));
        Assert.True(_repo.FindByUsername("gmtest")!.HasItem(2008));
        Assert.Contains("inventory", _syncs);
    }

    [Fact]
    public void EquipRejectsUnownedWrongSlotAndUnwearable()
    {
        // 未持有不能穿（ApplyEquipChange 本身会造物品，GM 层必须先校验）。
        Assert.Throws<ArgumentException>(() => _gm.EquipItem("gmtest", 2082, null));
        // 槽位大类不符。
        Assert.Throws<ArgumentException>(() => _gm.EquipItem("gmtest", 2008, 148));
        // 喇叭 cat15 不可穿戴。
        Assert.Throws<ArgumentException>(() => _gm.EquipItem("gmtest", 10008, null));
        // 未穿戴不能卸。
        Assert.Throws<ArgumentException>(() => _gm.UnequipItem("gmtest", 2008));
    }

    [Fact]
    public void SetItemCountAndDeleteByZero()
    {
        _gm.SetItemCount("gmtest", 10008, 42);
        Assert.Equal(
            42,
            _repo.FindByUsername("gmtest")!.Inventory.First(e => e.ItemId == 10008).Count);

        _gm.SetItemCount("gmtest", 10008, 0);
        Assert.False(_repo.FindByUsername("gmtest")!.HasItem(10008));
        Assert.Throws<ArgumentException>(() => _gm.SetItemCount("gmtest", 10008, -1));
    }

    [Fact]
    public void AccountDetailCarriesSlotsAndCharacters()
    {
        var detail = _gm.GetAccountDetail("gmtest");
        Assert.Equal(50, detail["cash"]);
        Assert.NotNull(detail["characters"]);
        var inventory = (List<object?>)detail["inventory"]!;
        var card = inventory
            .Cast<Dictionary<string, object?>>()
            .First(e => (int)e["itemId"]! == 2082);
        Assert.Equal(true, card["equipped"]);
        Assert.Equal(6, card["equipGroup"]);
        Assert.Equal(4, card["subSlot"]);
        Assert.Contains("/api/shop/image?", (string)card["imageUrl"]!);
    }
}
