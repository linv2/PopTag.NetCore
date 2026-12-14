using BnbEmu.Server.Domain;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Services;

/// <summary>
/// 对照原 service/MarketServiceTest.kt 逐项移植（构造注入替代全局单例装配）。
/// 另补 SQLite 市场存储的持久化/原子下架用例与关键词/买自己等边界。
/// </summary>
public sealed class MarketServiceTest
{
    private readonly PlayerProfile _seller;
    private readonly PlayerProfile _buyer;
    private readonly MarketService _market;

    public MarketServiceTest()
    {
        var repo = new InMemoryPlayerRepository();
        _market = new MarketService(new InMemoryMarketListingStore(), repo);
        _seller = new PlayerProfile(
            10001, "seller", charName: "卖家", lucci: 1000,
            inventory: [new UserItemEntry(2008), new UserItemEntry(2008)]);
        _buyer = new PlayerProfile(
            10002, "buyer", charName: "买家", lucci: 5000, inventory: []);
        repo.Save(_seller);
        repo.Save(_buyer);
    }

    [Fact]
    public void RegisterDeductsBagAndListingIsVisible()
    {
        var result = _market.Register(_seller, 2008, 300);
        Assert.IsType<MarketService.Result.Ok>(result);
        Assert.Equal(1, _seller.Items.Count(i => i.ItemId == 2008));
        var list = _market.ActiveListings();
        Assert.Single(list);
        Assert.Equal(300, list[0].Price);
        Assert.Equal("卖家", list[0].SellerName);
        Assert.Single(_market.MyListings(_seller.UserId));
    }

    [Fact]
    public void RegisterWithInvalidPriceOrMissingItemFails()
    {
        Assert.IsType<MarketService.Result.Fail>(_market.Register(_seller, 2008, 0));
        Assert.IsType<MarketService.Result.Fail>(_market.Register(_seller, 999999, 100));
    }

    [Fact]
    public void StopSellingReturnsItemAndNonSellerCannotStop()
    {
        var ok = Assert.IsType<MarketService.Result.Ok>(_market.Register(_seller, 2008, 300));
        Assert.IsType<MarketService.Result.Fail>(_market.StopSelling(_buyer, ok.Listing.Id));
        Assert.IsType<MarketService.Result.Ok>(_market.StopSelling(_seller, ok.Listing.Id));
        Assert.Equal(2, _seller.Items.Count(i => i.ItemId == 2008));
        Assert.Empty(_market.ActiveListings());
    }

    [Fact]
    public void BuyChargesBuyerTransfersItemAndPaysSeller()
    {
        _market.Register(_seller, 2008, 300);
        _market.RememberList(_buyer.UserId, _market.ActiveListings());
        var result = _market.Buy(_buyer, 0);
        Assert.IsType<MarketService.Result.Ok>(result);
        Assert.Equal(4700, _buyer.Lucci);
        Assert.True(_buyer.HasItem(2008));
        Assert.Equal(1300, _seller.Lucci);
        Assert.Empty(_market.ActiveListings());
    }

    [Fact]
    public void BuyWithInsufficientBalanceFailsWithoutCharging()
    {
        _market.Register(_seller, 2008, 99999);
        _market.RememberList(_buyer.UserId, _market.ActiveListings());
        Assert.IsType<MarketService.Result.Fail>(_market.Buy(_buyer, 0));
        Assert.Equal(5000, _buyer.Lucci);
        Assert.Single(_market.ActiveListings());
    }

    [Fact]
    public void ChangePriceOnlyBySeller()
    {
        var ok = Assert.IsType<MarketService.Result.Ok>(_market.Register(_seller, 2008, 300));
        Assert.IsType<MarketService.Result.Fail>(_market.ChangePrice(_buyer, ok.Listing.Id, 200));
        var result = Assert.IsType<MarketService.Result.Ok>(
            _market.ChangePrice(_seller, ok.Listing.Id, 200));
        Assert.Equal(200, result.Listing.Price);
    }

    [Fact]
    public void BuyOwnListingAndWithoutListContextFail()
    {
        _market.Register(_seller, 2008, 300);
        Assert.IsType<MarketService.Result.Fail>(_market.Buy(_buyer, 0));
        _market.RememberList(_seller.UserId, _market.ActiveListings());
        Assert.IsType<MarketService.Result.Fail>(_market.Buy(_seller, 0));
        Assert.Equal(1000, _seller.Lucci);
        Assert.Single(_market.ActiveListings());
    }

    [Fact]
    public void ActiveListingsFiltersBySellerKeyword()
    {
        _market.Register(_seller, 2008, 300);
        Assert.Single(_market.ActiveListings("卖"));
        Assert.Empty(_market.ActiveListings("不存在"));
        Assert.Single(_market.ActiveListings(""));
    }
}

/// <summary>SQLite 市场存储：同库持久化、原子下架、改价与缺失记录语义。</summary>
public sealed class SqliteMarketListingStoreTest : IDisposable
{
    private readonly string _tempDir =
        Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "bnbemu-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public void ListingsPersistAcrossRestartsInSameDatabaseAsPlayers()
    {
        var dbPath = Path.Combine(_tempDir, "bnb.db");
        int listingId;
        using (var players = new SqlitePlayerRepository(dbPath))
        using (var market = new SqliteMarketListingStore(dbPath))
        {
            var seller = players.GetOrCreateByUsername("market_seller");
            var listing = market.Insert(
                seller.UserId, seller.CharName, 2008, 300, 1799999999000L);
            listingId = listing.Id;
            Assert.Equal(1, listing.Status);
        }

        using var reopened = new SqliteMarketListingStore(dbPath);
        var active = reopened.Active().Single();
        Assert.Equal(listingId, active.Id);
        Assert.Equal(2008, active.ItemId);
        Assert.Equal(300, active.Price);

        var updated = reopened.UpdatePrice(listingId, 250);
        Assert.Equal(250, updated.Price);

        // 原子下架：第一次成功，第二次（已下架）失败。
        Assert.True(reopened.TryDeactivate(listingId));
        Assert.False(reopened.TryDeactivate(listingId));
        Assert.Empty(reopened.Active());
        Assert.Equal(0, reopened.ById(listingId)!.Status);

        Assert.Throws<KeyNotFoundException>(() => reopened.UpdatePrice(999999, 1));
    }

    [Fact]
    public void MarketBuyPersistsAcrossSqliteStores()
    {
        var dbPath = Path.Combine(_tempDir, "trade.db");
        using var players = new SqlitePlayerRepository(dbPath);
        using var store = new SqliteMarketListingStore(dbPath);
        var market = new MarketService(store, players);
        var seller = players.GetOrCreateByUsername("sqlite_seller");
        var buyer = players.GetOrCreateByUsername("sqlite_buyer");
        lock (seller)
        {
            seller.Lucci = 1000;
        }

        players.Save(seller);
        // 直接经服务上架需要背包有物品：用 GM 同款方式经档案库存注入需内部列表，
        // 测试改走仓储保存一份带物品的档案实例。
        var sellerWithItem = new PlayerProfile(
            seller.UserId, seller.Username, charName: seller.CharName, lucci: 1000,
            inventory: [new UserItemEntry(2008)]);
        players.Save(sellerWithItem);
        lock (buyer)
        {
            buyer.Lucci = 5000;
        }

        players.Save(buyer);

        Assert.IsType<MarketService.Result.Ok>(market.Register(sellerWithItem, 2008, 300));
        market.RememberList(buyer.UserId, market.ActiveListings());
        Assert.IsType<MarketService.Result.Ok>(market.Buy(buyer, 0));
        Assert.Equal(4700, buyer.Lucci);
        Assert.Equal(1300, sellerWithItem.Lucci);
        Assert.Empty(market.ActiveListings());
    }
}
