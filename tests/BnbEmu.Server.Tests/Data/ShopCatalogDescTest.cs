using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Gm;
using BnbEmu.Server.Persistence;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

/// <summary>
/// 商城图标 desc 保留与无本体资源物品过滤回归（2026-12-17 静态核对）。
/// 客户端商城图标：cat 9/21/22/23 直接读目录 desc（CA.exe 0x00661BE6），
/// cat 33 定义图标为空串回落 desc；desc 被瘦身清空时图标回落
/// Icon/Set_defaulticon。本体记录在英文版客户端不存在的可预览物品
/// （CharDeco 12 + 纸娃娃 1 + 表情 7-555 共 27）不进下发目录，
/// 点击预览变灰/穿不上且买了也用不了；定义表仍保留（已购副本可用）。
/// </summary>
public sealed class ShopCatalogDescTest
{
    [Fact]
    public void 图标靠desc的分类下发保留desc()
    {
        var items = ShopCatalogData.DefaultItems;
        var descIconCategories = new[]
        {
            ItemCategory.PremiumTicket,
            ItemCategory.ShopSet21,
            ItemCategory.ShopSet22,
            ItemCategory.ShopSet23,
            ItemCategory.DoubleCard,
        };

        foreach (var category in descIconCategories)
        {
            var rows = items.Where(item => item.Category == category).ToList();
            Assert.NotEmpty(rows);
            Assert.All(rows, item => Assert.False(
                string.IsNullOrEmpty(item.Desc),
                $"cat={category} prodId={item.OrigProdId} desc 不可为空（图标资源名）"));
        }

        // 高级票/双倍卡 desc 是具体图标记录名，不是套装默认图。
        Assert.Contains(items, item => item.Desc == "Item/PremiumTicketDay");
        Assert.Contains(items, item => item.Desc == "Item/DoubleExp01");
        Assert.Contains(items, item => item.Desc == "Icon/Set_defaulticon");
    }

    [Fact]
    public void 无本体资源物品不进下发目录但定义保留()
    {
        var itemIds = ShopCatalogData.DefaultItems.Select(item => item.ItemId).ToHashSet();

        // CharDeco 本体缺失样本、纸娃娃 A19_30_3001、表情 7-555 样本。
        Assert.DoesNotContain(900000207, itemIds);
        Assert.DoesNotContain(900603141, itemIds);
        Assert.DoesNotContain(979033001, itemIds);
        Assert.DoesNotContain(985000083, itemIds);
        Assert.DoesNotContain(985310083, itemIds);

        // 定义表不删：已购副本与背包同步仍能查到定义。
        Assert.NotNull(ItemDefCatalog.Find(900000207));
        Assert.NotNull(ItemDefCatalog.Find(979033001));
        Assert.NotNull(ItemDefCatalog.Find(985000083));

        // 幻影 MotionBlur 走残影分支不查 CharDeco 本体，必须留在目录。
        Assert.Contains(900800001, itemIds);
    }

    [Fact]
    public void 无本体资源四十件已从服务端商城与GM彻底去掉()
    {
        // 队长 2026-12-17 要求「在服务端直接去掉这些产品」：下发目录与
        // GM 商城同源于 BaseDefaultItems，40 件（CharDeco 12 + 纸娃娃 1 +
        // 表情 27）两边都不应出现，GM 也不能维护/误上架；定义与已购
        // 背包副本保留（上一用例守护）。
        int[] removedItemIds =
        [
            900000207, 900000247, 900000296, 900000310, 900000317,
            900300081, 900300085, 900600075, 900600108, 900600170,
            900603093, 900603141, 979033001,
            985000083, 985010083, 985020083, 985030083, 985040083,
            985050083, 985060083, 985070083, 985080083, 985090083,
            985100083, 985110083, 985120083, 985130083, 985140083,
            985150083, 985160083, 985170083, 985180083, 985190083,
            985240083, 985250083, 985260083, 985270083, 985280083,
            985290083, 985310083,
        ];
        Assert.Equal(40, removedItemIds.Length);
        Assert.Equal(11968, ShopCatalogData.BaseDefaultItems.Count);
        Assert.Equal(11968, ShopCatalogData.DefaultItems.Count);

        var baseItems = ShopCatalogData.BaseDefaultItems;
        var snapshot = ShopCatalogData.BuildSnapshot(
            baseItems, new Dictionary<int, ShopItemOverride>());
        using var store = new InMemoryShopOverrideStore();
        var gm = new GmShopService(
            store,
            applyOverrides: overrides =>
                snapshot = ShopCatalogData.BuildSnapshot(baseItems, overrides),
            currentSnapshot: () => snapshot,
            baseItems: () => baseItems);

        foreach (var itemId in removedItemIds)
        {
            Assert.DoesNotContain(baseItems, item => item.ItemId == itemId);
            Assert.Equal(0, gm.ListItems(-1, itemId.ToString(), "all", false, 1, 10)["total"]);
            Assert.Empty((List<object?>)gm.ListByItemId(itemId)["items"]!);
            // orig_prod_id 与 item_id 同号，GM 维护入口直接拒绝，无法误上架。
            Assert.Throws<ArgumentException>(
                () => gm.UpdateItem(itemId, price1: null, price2: null, listed: true));
        }
    }

    [Fact]
    public void 下发目录包不超客户端收包缓冲()
    {
        // 客户端收包缓冲 0x1FFFE = 131070B（CClientSocket 构造 FUN_0064c29c）；
        // desc 保留 65 行后仍须在上限内。
        Assert.True(
            ShopCatalogData.CachedBlob.Length <= 131070,
            $"op 65 目录块 {ShopCatalogData.CachedBlob.Length}B 超过 131070B");
    }
}
