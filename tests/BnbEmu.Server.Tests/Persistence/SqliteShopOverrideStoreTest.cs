using BnbEmu.Server.Gm;
using BnbEmu.Server.Persistence;
using Xunit;

namespace BnbEmu.Server.Tests.Persistence;

/// <summary>
/// 商城覆盖层 SQLite 存储与图片接入位测试（内存库/临时目录，不开真实监听）。
/// </summary>
public sealed class SqliteShopOverrideStoreTest
{
    [Fact]
    public void RoundTripUpsertDeleteClear()
    {
        using var store = new SqliteShopOverrideStore(":memory:");
        store.Upsert(new ShopItemOverride(9001, 555, 555, false, 123));
        store.UpsertMany(
        [
            new ShopItemOverride(9002, 10, 10, null, 124),
            new ShopItemOverride(9001, 666, 666, true, 125),
        ]);

        var all = store.LoadAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(666, all[9001].Price1);
        Assert.True(all[9001].Listed);

        store.Delete(9001);
        Assert.Single(store.LoadAll());

        // 空覆盖写入等价删除。
        store.Upsert(new ShopItemOverride(9002, null, null, null, 126));
        Assert.Empty(store.LoadAll());

        store.Upsert(new ShopItemOverride(9003, 1, 1, null, 127));
        store.Clear();
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void ImageFallsBackToPlaceholderAndFindsRealIcon()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "gm-images-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var images = new GmShopImages(directory);
            var placeholder = images.GetImage(itemId: 1001, origProdId: 9001, category: 14);
            Assert.False(placeholder.IsRealIcon);
            Assert.StartsWith("image/svg+xml", placeholder.ContentType);
            Assert.Contains("占位图", System.Text.Encoding.UTF8.GetString(placeholder.Bytes));

            // item_id 命名优先于 orig_prod_id 回退。
            File.WriteAllBytes(Path.Combine(directory, "9001.png"), [1, 2, 3]);
            var byOrig = images.GetImage(1001, 9001, 14);
            Assert.True(byOrig.IsRealIcon);
            Assert.Equal([1, 2, 3], byOrig.Bytes);

            File.WriteAllBytes(Path.Combine(directory, "1001.png"), [4, 5]);
            var byItem = images.GetImage(1001, 9001, 14);
            Assert.Equal([4, 5], byItem.Bytes);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PlaceholderEscapesName()
    {
        var svg = GmShopImages.PlaceholderSvg(19, "<script>alert(1)</script>");
        Assert.DoesNotContain("<script>", svg);
        Assert.Contains("&lt;script&gt;", svg);
    }
}
