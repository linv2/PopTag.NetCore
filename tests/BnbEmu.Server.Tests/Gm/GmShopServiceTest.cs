using BnbEmu.Server.Data;
using BnbEmu.Server.Gm;
using BnbEmu.Server.Persistence;
using Xunit;

namespace BnbEmu.Server.Tests.Gm;

/// <summary>
/// GM 商城维护服务级测试：内存覆盖层 + 纯函数快照注入，不触碰全局目录、
/// 不开真实监听（禁止随机端口/网络批准卡，用户规则 2026-12-14）。
/// </summary>
public sealed class GmShopServiceTest
{
    private readonly InMemoryShopOverrideStore _store = new();
    private readonly List<ShopItemEntry> _baseItems;
    private ShopCatalogSnapshot _snapshot;
    private readonly GmShopService _service;

    public GmShopServiceTest()
    {
        _baseItems =
        [
            Entry(1, 9001, 14, "红色水泡", 100),
            Entry(2, 9002, 14, "蓝色水泡", 200),
            Entry(3, 9003, 19, "纸娃娃上衣", 300),
        ];
        _snapshot = ShopCatalogData.BuildSnapshot(
            _baseItems, new Dictionary<int, ShopItemOverride>());
        _service = new GmShopService(
            _store,
            applyOverrides: overrides =>
                _snapshot = ShopCatalogData.BuildSnapshot(_baseItems, overrides),
            currentSnapshot: () => _snapshot,
            baseItems: () => _baseItems);
    }

    private static ShopItemEntry Entry(
        int prodId, int origProdId, int category, string name, int price) =>
        new(
            ProdId: prodId,
            Category: category,
            Name: name,
            PeriodType: 1,
            ItemId: 1000 + origProdId,
            Count: 1,
            Desc: "",
            Tail: new ShopItemTail(Price1: price, Price2: price, PayType: 1))
        {
            OrigProdId = origProdId,
        };

    [Fact]
    public void CategoriesAndPaging()
    {
        var categories = _service.GetCategories();
        Assert.Equal(3, categories["totalItems"]);
        Assert.Equal(3, categories["listedItems"]);

        var page = _service.ListItems(-1, "", "all", false, page: 1, size: 2);
        Assert.Equal(3, page["total"]);
        Assert.Equal(2, ((List<object?>)page["items"]!).Count);

        var searched = _service.ListItems(14, "蓝色", "all", false, page: 1, size: 48);
        Assert.Equal(1, searched["total"]);
    }

    [Fact]
    public void UpdatePriceSyncsBothPricesAndPersists()
    {
        var hashBefore = _snapshot.CatalogHash;
        var result = _service.UpdateItem(9002, price1: 555, price2: null, listed: null);

        Assert.NotEqual(hashBefore, result["catalogHash"]);
        Assert.Equal(555, _snapshot.ByProdId[2].Tail.Price1);
        Assert.Equal(555, _snapshot.ByProdId[2].Tail.Price2);
        Assert.Equal(555, _store.LoadAll()[9002].Price1);

        var item = (Dictionary<string, object?>)result["item"]!;
        Assert.Equal(200, item["basePrice1"]);
        Assert.Equal(true, item["modified"]);
        Assert.Contains("/api/shop/image?", (string)item["imageUrl"]!);
    }

    [Fact]
    public void UnlistThenResetRestores()
    {
        _service.UpdateItem(9001, price1: null, price2: null, listed: false);
        Assert.False(_snapshot.ByProdId.ContainsKey(1));
        Assert.Equal(2, _snapshot.Items.Count);

        var unlisted = _service.ListItems(-1, "", "unlisted", false, 1, 48);
        Assert.Equal(1, unlisted["total"]);

        _service.ResetItem(9001);
        Assert.True(_snapshot.ByProdId.ContainsKey(1));
        Assert.Empty(_store.LoadAll());
    }

    [Fact]
    public void BatchUpdateAndResetAll()
    {
        var result = _service.BatchUpdate([9001, 9003], price1: 10, price2: null, listed: false);
        Assert.Equal(2, result["updated"]);
        Assert.Single(_snapshot.Items);

        _service.ResetItems([]);
        Assert.Equal(3, _snapshot.Items.Count);
        Assert.Empty(_store.LoadAll());
    }

    [Fact]
    public void InvalidPriceAndUnknownItemRejected()
    {
        Assert.Throws<ArgumentException>(
            () => _service.UpdateItem(9001, price1: -1, price2: null, listed: null));
        Assert.Throws<ArgumentException>(
            () => _service.UpdateItem(424242, price1: 1, price2: null, listed: null));
        Assert.Throws<ArgumentException>(
            () => _service.BatchUpdate([], price1: 1, price2: null, listed: null));
    }

    [Fact]
    public void UpdateBackToBaseClearsOverride()
    {
        _service.UpdateItem(9001, price1: 999, price2: null, listed: false);
        Assert.Single(_store.LoadAll());

        _service.UpdateItem(9001, price1: 100, price2: null, listed: true);
        Assert.Empty(_store.LoadAll());
    }
}
