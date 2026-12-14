using BnbEmu.Server.Data;
using BnbEmu.Server.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Gm;

/// <summary>
/// GM 商城维护业务层：分类/分页查询、改价、上下架、恢复默认、批量操作。
/// 改动先落 SQLite 覆盖层（shop_item_overrides），再重建目录快照原子替换热更新；
/// 基础目录文件永不改写。扣款只认 price1+pay_type，price2 疑似客户端展示字段，
/// GM 改价默认两者同步写（待实机确认展示语义）。
/// 已打开商城界面的玩家不会被主动刷新，须退出重进商城（op 17 版本比对后拉新目录）。
/// </summary>
public sealed class GmShopService
{
    /// <summary>GM 改价上限（防误填；现表价格区间 500~2,000,000）。</summary>
    public const int MaxPrice = 100_000_000;

    /// <summary>批量操作单次上限。</summary>
    public const int MaxBatchSize = 5000;

    // category 中文名：语义经调研核对（desc/定义表/Constants），但无客户端页签对应表，
    // 页签名称与顺序待实机截图校准，不要声称与客户端页签逐一对应。
    private static readonly IReadOnlyDictionary<int, string> CategoryNames =
        new Dictionary<int, string>
        {
            [1] = "战斗道具",
            [2] = "房间道具",
            [3] = "角色表情/动作",
            [4] = "胜利动画",
            [9] = "高级票",
            [10] = "装扮背景",
            [12] = "角色特效",
            [13] = "道具袋",
            [14] = "水泡皮肤",
            [15] = "喇叭/消耗品",
            [18] = "名牌背景",
            [19] = "纸娃娃",
            [20] = "超级幻影",
            [21] = "套装",
            [22] = "套装",
            [23] = "套装",
            [28] = "段位装饰",
            [29] = "天梯装饰",
            [31] = "情侣戒指",
            [33] = "双倍卡",
            [36] = "用户称号",
            [41] = "纸娃娃优惠券",
        };

    private readonly IShopOverrideStore _store;
    private readonly Func<IReadOnlyDictionary<int, ShopItemOverride>, ShopCatalogSnapshot> _applyOverrides;
    private readonly Func<ShopCatalogSnapshot> _currentSnapshot;
    private readonly Func<IReadOnlyList<ShopItemEntry>> _baseItems;
    private readonly ILogger _logger;
    private readonly object _writeGate = new();

    /// <param name="store">覆盖层存储（构造注入）。</param>
    /// <param name="applyOverrides">热更新入口（缺省走 ShopCatalogData.ApplyOverrides；测试可注入纯函数）。</param>
    /// <param name="currentSnapshot">当前快照读取（缺省走 ShopCatalogData.Current）。</param>
    /// <param name="baseItems">基础条目读取（缺省走 ShopCatalogData.BaseDefaultItems）。</param>
    /// <param name="logger">日志（可空）。</param>
    public GmShopService(
        IShopOverrideStore store,
        Func<IReadOnlyDictionary<int, ShopItemOverride>, ShopCatalogSnapshot>? applyOverrides = null,
        Func<ShopCatalogSnapshot>? currentSnapshot = null,
        Func<IReadOnlyList<ShopItemEntry>>? baseItems = null,
        ILogger<GmShopService>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _applyOverrides = applyOverrides ?? ShopCatalogData.ApplyOverrides;
        _currentSnapshot = currentSnapshot ?? (() => ShopCatalogData.Current);
        _baseItems = baseItems ?? (() => ShopCatalogData.BaseDefaultItems);
        _logger = logger ?? NullLogger<GmShopService>.Instance;
    }

    /// <summary>分类中文名（未知分类保留分类号并注明待校准）。</summary>
    public static string CategoryName(int category) =>
        CategoryNames.TryGetValue(category, out var name) ? name : $"分类{category}（待校准）";

    /// <summary>启动时把已持久化覆盖层套到目录快照（组合根调用一次）。</summary>
    public ShopCatalogSnapshot ApplyPersistedOverrides()
    {
        var overrides = _store.LoadAll();
        var snapshot = _applyOverrides(overrides);
        _logger.LogInformation(
            "[GM商城] 已套用覆盖层 {Count} 条，目录哈希 {Hash}，在售 {Listed}/{Total}",
            snapshot.Overrides.Count, snapshot.CatalogHash, snapshot.Items.Count, snapshot.AllItems.Count);
        return snapshot;
    }

    public Dictionary<string, object?> GetCategories()
    {
        var snapshot = _currentSnapshot();
        var categories = snapshot.AllItems
            .GroupBy(item => item.Category)
            .OrderBy(group => group.Key)
            .Select(group => (object?)new Dictionary<string, object?>
            {
                ["category"] = group.Key,
                ["name"] = CategoryName(group.Key),
                ["count"] = group.Count(),
                ["listedCount"] = group.Count(item => snapshot.IsListed(item.OrigProdId)),
                ["modifiedCount"] = group.Count(item => snapshot.Overrides.ContainsKey(item.OrigProdId)),
            })
            .ToList();
        return Summary(snapshot, categories: categories);
    }

    /// <summary>分页查询（分类/搜索/上下架/只看已修改筛选；12054 件不一次全量下发）。</summary>
    public Dictionary<string, object?> ListItems(
        int category, string query, string listedFilter, bool modifiedOnly, int page, int size)
    {
        var snapshot = _currentSnapshot();
        var baseByOrigId = _baseItems().ToDictionary(item => item.OrigProdId);
        var needle = (query ?? string.Empty).Trim();
        var filtered = snapshot.AllItems.Where(item =>
            (category < 0 || item.Category == category)
            && listedFilter switch
            {
                "listed" => snapshot.IsListed(item.OrigProdId),
                "unlisted" => !snapshot.IsListed(item.OrigProdId),
                _ => true,
            }
            && (!modifiedOnly || snapshot.Overrides.ContainsKey(item.OrigProdId))
            && (needle.Length == 0
                || item.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || item.ItemId.ToString() == needle
                || item.OrigProdId.ToString() == needle)).ToList();

        var pageSize = Math.Clamp(size, 1, 200);
        var pageNo = Math.Max(page, 1);
        var slice = filtered.Skip((pageNo - 1) * pageSize).Take(pageSize);
        var result = Summary(snapshot);
        result["total"] = filtered.Count;
        result["page"] = pageNo;
        result["size"] = pageSize;
        result["items"] = slice
            .Select(item => (object?)ItemView(item, baseByOrigId[item.OrigProdId], snapshot))
            .ToList();
        return result;
    }

    /// <summary>
    /// 改单件：price1/price2/listed 均为可选字段，未传保持现状；
    /// 只传一个价格时另一个同步写为同值（price2 疑似展示字段，保持两者一致语义）。
    /// 改回与基础目录完全一致时自动删覆盖行。
    /// </summary>
    public Dictionary<string, object?> UpdateItem(
        int origProdId, int? price1, int? price2, bool? listed)
    {
        ValidatePrice(price1, nameof(price1));
        ValidatePrice(price2, nameof(price2));
        lock (_writeGate)
        {
            var baseItem = FindBaseItem(origProdId);
            var overrides = new Dictionary<int, ShopItemOverride>(_store.LoadAll());
            overrides.TryGetValue(origProdId, out var existing);

            var newPrice1 = price1 ?? price2 ?? existing?.Price1;
            var newPrice2 = price2 ?? price1 ?? existing?.Price2;
            var newListed = listed ?? existing?.Listed;
            var updated = Normalize(baseItem, newPrice1, newPrice2, newListed);
            _store.Upsert(updated);
            if (updated.IsEmpty)
            {
                overrides.Remove(origProdId);
            }
            else
            {
                overrides[origProdId] = updated;
            }

            var snapshot = _applyOverrides(overrides);
            _logger.LogInformation(
                "[GM商城] 改商品 origProdId={OrigProdId} name={Name} price={Price1}/{Price2} listed={Listed} hash={Hash}",
                origProdId, baseItem.Name, newPrice1, newPrice2, newListed, snapshot.CatalogHash);
            var result = Summary(snapshot);
            result["message"] = $"已更新「{baseItem.Name}」，玩家重进商城后看到新目录";
            result["item"] = ItemView(
                snapshot.AllByOrigProdId[origProdId], baseItem, snapshot);
            return result;
        }
    }

    /// <summary>单件恢复默认（清除覆盖）。</summary>
    public Dictionary<string, object?> ResetItem(int origProdId)
    {
        lock (_writeGate)
        {
            var baseItem = FindBaseItem(origProdId);
            _store.Delete(origProdId);
            var snapshot = _applyOverrides(_store.LoadAll());
            _logger.LogInformation(
                "[GM商城] 恢复默认 origProdId={OrigProdId} name={Name} hash={Hash}",
                origProdId, baseItem.Name, snapshot.CatalogHash);
            var result = Summary(snapshot);
            result["message"] = $"「{baseItem.Name}」已恢复默认价格与上架状态";
            result["item"] = ItemView(
                snapshot.AllByOrigProdId[origProdId], baseItem, snapshot);
            return result;
        }
    }

    /// <summary>批量上下架/批量改价（同批一次落库一次重建，避免逐件热更新）。</summary>
    public Dictionary<string, object?> BatchUpdate(
        IReadOnlyCollection<int> origProdIds, int? price1, int? price2, bool? listed)
    {
        ValidatePrice(price1, nameof(price1));
        ValidatePrice(price2, nameof(price2));
        if (origProdIds.Count == 0)
        {
            throw new ArgumentException("origProdIds 不能为空");
        }

        if (origProdIds.Count > MaxBatchSize)
        {
            throw new ArgumentException($"批量上限 {MaxBatchSize} 件，实得 {origProdIds.Count}");
        }

        if (price1 is null && price2 is null && listed is null)
        {
            throw new ArgumentException("批量操作至少指定 price1/price2/listed 之一");
        }

        lock (_writeGate)
        {
            var baseByOrigId = _baseItems().ToDictionary(item => item.OrigProdId);
            var unknown = origProdIds.Where(id => !baseByOrigId.ContainsKey(id)).ToList();
            if (unknown.Count > 0)
            {
                throw new ArgumentException(
                    $"商城目录不存在 origProdId: {string.Join(", ", unknown.Take(10))}");
            }

            var overrides = new Dictionary<int, ShopItemOverride>(_store.LoadAll());
            var updates = new List<ShopItemOverride>();
            foreach (var origProdId in origProdIds.Distinct())
            {
                overrides.TryGetValue(origProdId, out var existing);
                var updated = Normalize(
                    baseByOrigId[origProdId],
                    price1 ?? price2 ?? existing?.Price1,
                    price2 ?? price1 ?? existing?.Price2,
                    listed ?? existing?.Listed);
                updates.Add(updated);
                if (updated.IsEmpty)
                {
                    overrides.Remove(origProdId);
                }
                else
                {
                    overrides[origProdId] = updated;
                }
            }

            _store.UpsertMany(updates);
            var snapshot = _applyOverrides(overrides);
            _logger.LogInformation(
                "[GM商城] 批量更新 {Count} 件 price={Price1}/{Price2} listed={Listed} hash={Hash}",
                updates.Count, price1, price2, listed, snapshot.CatalogHash);
            var result = Summary(snapshot);
            result["updated"] = updates.Count;
            result["message"] = $"已批量更新 {updates.Count} 件，玩家重进商城后看到新目录";
            return result;
        }
    }

    /// <summary>批量恢复默认；origProdIds 为空表示全部恢复默认。</summary>
    public Dictionary<string, object?> ResetItems(IReadOnlyCollection<int> origProdIds)
    {
        lock (_writeGate)
        {
            if (origProdIds.Count == 0)
            {
                _store.Clear();
            }
            else
            {
                if (origProdIds.Count > MaxBatchSize)
                {
                    throw new ArgumentException($"批量上限 {MaxBatchSize} 件，实得 {origProdIds.Count}");
                }

                _store.DeleteMany(origProdIds.Distinct().ToList());
            }

            var snapshot = _applyOverrides(_store.LoadAll());
            _logger.LogInformation(
                "[GM商城] 批量恢复默认 {Count} hash={Hash}",
                origProdIds.Count == 0 ? "全部" : origProdIds.Count.ToString(), snapshot.CatalogHash);
            var result = Summary(snapshot);
            result["updated"] = origProdIds.Count;
            result["message"] = origProdIds.Count == 0
                ? "全部商城物品已恢复默认"
                : $"已恢复默认 {origProdIds.Count} 件";
            return result;
        }
    }

    /// <summary>
    /// 按 itemId 查商城条目（背包物品跳转商城联动用；同一 itemId 可能对应多条商品，
    /// 全部返回并标上下架状态，无条目返回空列表）。
    /// </summary>
    public Dictionary<string, object?> ListByItemId(int itemId)
    {
        if (itemId <= 0)
        {
            throw new ArgumentException("itemId 必须为正数");
        }

        var snapshot = _currentSnapshot();
        var baseByOrigId = _baseItems().ToDictionary(item => item.OrigProdId);
        var result = Summary(snapshot);
        result["itemId"] = itemId;
        result["items"] = snapshot.AllItems
            .Where(item => item.ItemId == itemId)
            .Select(item => (object?)ItemView(item, baseByOrigId[item.OrigProdId], snapshot))
            .ToList();
        return result;
    }

    private ShopItemEntry FindBaseItem(int origProdId) =>
        _baseItems().FirstOrDefault(item => item.OrigProdId == origProdId)
        ?? throw new ArgumentException($"商城目录不存在 origProdId: {origProdId}");

    // 与基础目录一致的字段不存覆盖：价格等于基础价、listed=true（基础默认在售）都归一为 null。
    private static ShopItemOverride Normalize(
        ShopItemEntry baseItem, int? price1, int? price2, bool? listed) => new(
        OrigProdId: baseItem.OrigProdId,
        Price1: price1 == baseItem.Tail.Price1 ? null : price1,
        Price2: price2 == baseItem.Tail.Price2 ? null : price2,
        Listed: listed == true ? null : listed,
        UpdatedAtMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private static void ValidatePrice(int? price, string field)
    {
        if (price is < 0 or > MaxPrice)
        {
            throw new ArgumentException($"{field} 必须在 0~{MaxPrice} 之间，实得 {price}");
        }
    }

    private static Dictionary<string, object?> Summary(
        ShopCatalogSnapshot snapshot, List<object?>? categories = null)
    {
        var result = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["catalogHash"] = snapshot.CatalogHash,
            ["totalItems"] = snapshot.AllItems.Count,
            ["listedItems"] = snapshot.Items.Count,
            ["modifiedCount"] = snapshot.Overrides.Count,
        };
        if (categories is not null)
        {
            result["categories"] = categories;
        }

        return result;
    }

    private static Dictionary<string, object?> ItemView(
        ShopItemEntry item, ShopItemEntry baseItem, ShopCatalogSnapshot snapshot) => new()
    {
        ["origProdId"] = item.OrigProdId,
        ["prodId"] = item.ProdId,
        ["itemId"] = item.ItemId,
        ["name"] = item.Name,
        ["category"] = item.Category,
        ["categoryName"] = CategoryName(item.Category),
        ["periodType"] = item.PeriodType,
        ["count"] = item.Count,
        ["payType"] = item.Tail.PayType,
        ["currency"] = item.Currency.ToString(),
        ["price1"] = item.Tail.Price1,
        ["price2"] = item.Tail.Price2,
        ["basePrice1"] = baseItem.Tail.Price1,
        ["basePrice2"] = baseItem.Tail.Price2,
        ["listed"] = snapshot.IsListed(item.OrigProdId),
        ["modified"] = snapshot.Overrides.ContainsKey(item.OrigProdId),
        ["imageUrl"] = $"/api/shop/image?itemId={item.ItemId}&origProdId={item.OrigProdId}&cat={item.Category}",
    };
}
