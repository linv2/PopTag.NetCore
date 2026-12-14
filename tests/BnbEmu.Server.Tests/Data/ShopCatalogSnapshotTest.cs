using BnbEmu.Server.Data;
using BnbEmu.Server.Persistence;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

/// <summary>
/// 商城目录快照与 GM 覆盖层纯函数测试（不触碰全局当前快照，避免并行测试串扰）。
/// 守护：无覆盖逐字节一致、改价改哈希、下架留空号不移位、下架查不到（购买拒绝前提）。
/// </summary>
public sealed class ShopCatalogSnapshotTest
{
    private static ShopItemEntry Item(int prodId, int origProdId, int price) =>
        new(
            ProdId: prodId,
            Category: 14,
            Name: $"Item{origProdId}",
            PeriodType: 1,
            ItemId: 1000 + origProdId,
            Count: 1,
            Desc: "",
            Tail: new ShopItemTail(Price1: price, Price2: price, PayType: 1))
        {
            OrigProdId = origProdId,
        };

    private static List<ShopItemEntry> BaseItems() =>
        [Item(1, 9001, 100), Item(2, 9002, 200), Item(3, 9003, 300)];

    [Fact]
    public void NoOverridesMatchesBaseBytes()
    {
        var baseItems = BaseItems();
        var snapshot = ShopCatalogData.BuildSnapshot(
            baseItems, new Dictionary<int, ShopItemOverride>());

        Assert.Equal(3, snapshot.Items.Count);
        Assert.Equal(
            ShopCatalogData.Encode(baseItems),
            snapshot.CachedBlob);
        Assert.Empty(snapshot.Overrides);
    }

    [Fact]
    public void PriceOverrideChangesHashAndEffectivePrice()
    {
        var baseItems = BaseItems();
        var plain = ShopCatalogData.BuildSnapshot(
            baseItems, new Dictionary<int, ShopItemOverride>());
        var changed = ShopCatalogData.BuildSnapshot(
            baseItems,
            new Dictionary<int, ShopItemOverride>
            {
                [9002] = new(9002, Price1: 999, Price2: 999, Listed: null, UpdatedAtMs: 1),
            });

        Assert.NotEqual(plain.CatalogHash, changed.CatalogHash);
        Assert.Equal(999, changed.ByProdId[2].Price);
        Assert.Equal(999, changed.ByProdId[2].Tail.Price2);
        // 基础条目不被覆盖污染。
        Assert.Equal(200, baseItems[1].Price);
    }

    [Fact]
    public void UnlistedLeavesStableNumberGap()
    {
        var snapshot = ShopCatalogData.BuildSnapshot(
            BaseItems(),
            new Dictionary<int, ShopItemOverride>
            {
                [9002] = new(9002, Price1: null, Price2: null, Listed: false, UpdatedAtMs: 1),
            });

        // 下发目录只剩 1、3 号，编号不移位；下架号查不到（购买请求据此拒绝）。
        Assert.Equal([1, 3], snapshot.Items.Select(item => item.ProdId).ToArray());
        Assert.False(snapshot.ByProdId.ContainsKey(2));
        Assert.False(snapshot.ByOrigProdId.ContainsKey(9002));
        Assert.Equal(3, snapshot.AllItems.Count);
        Assert.False(snapshot.IsListed(9002));
        Assert.True(snapshot.IsListed(9001));
    }

    [Fact]
    public void UnknownOverrideIsIgnored()
    {
        var snapshot = ShopCatalogData.BuildSnapshot(
            BaseItems(),
            new Dictionary<int, ShopItemOverride>
            {
                [424242] = new(424242, Price1: 1, Price2: 1, Listed: false, UpdatedAtMs: 1),
            });

        Assert.Empty(snapshot.Overrides);
        Assert.Equal(3, snapshot.Items.Count);
    }
}
