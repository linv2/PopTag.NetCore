using BnbEmu.Server.Domain;
using BnbEmu.Server.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Services;

/// <summary>
/// 用户市场最小可用逻辑（对照原 service/MarketService.kt，2026-12-12，
/// 协议证据 ~/workspace/rea/trade-market-findings.md）。
///
/// 未钉死、待真机样本对的字段保守处理（与原版一致）：
/// - op326 首个 E4 按 itemId 解释（背包无此 itemId 时再按背包下标解释）；
/// - op329 E1 按「最近一次下发给该玩家的列表下标」解释，E4 忽略（疑数量）；
/// - 失败 result 码统一 1（成功 0），UMErr* 对应码待真机试；
/// - 列表条目 status 暂放 listingId（下架 op327 的 E4 与之对应，待真机确认）；
/// - 不抽税、不查物品可交易标志（首版全放行）。
///
/// 与原版的差异仅在装配与并发：原 object 全局单例 + 静态可变 store 改为构造注入；
/// 全部操作经实例锁串行（对应原单 EventLoop 语义，防 GM/多连接并发重复成交），
/// 跨存储（市场表 + 玩家档案）操作失败时做补偿回滚，避免扣物未上架/成交未收款。
/// </summary>
public sealed class MarketService
{
    /// <summary>上架有效期：7 天（毫秒）。</summary>
    public const long ListingDurationMs = 7L * 24 * 3600 * 1000;

    private readonly IMarketListingStore _store;
    private readonly IPlayerRepository _players;
    private readonly Func<long> _nowMs;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    /// <summary>每玩家最近一次收到的市场列表（op329 下标定位用）。</summary>
    private readonly Dictionary<int, IReadOnlyList<MarketListing>> _lastListByUser = new();

    /// <param name="store">市场上架存储（构造注入，替代原静态 MarketService.store）。</param>
    /// <param name="players">玩家档案仓储（成交落库/卖家收款用）。</param>
    /// <param name="nowMs">当前毫秒时钟（缺省系统时钟；测试可注入）。</param>
    /// <param name="logger">日志（可空）。</param>
    public MarketService(
        IMarketListingStore store,
        IPlayerRepository players,
        Func<long>? nowMs = null,
        ILogger<MarketService>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _players = players ?? throw new ArgumentNullException(nameof(players));
        _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _logger = logger ?? NullLogger<MarketService>.Instance;
    }

    /// <summary>市场操作结果：成功携带上架记录，失败携带中文原因（原 Result.Ok/Fail）。</summary>
    public abstract record Result
    {
        private Result()
        {
        }

        public sealed record Ok(MarketListing Listing) : Result;

        public sealed record Fail(string Reason) : Result;
    }

    /// <summary>在售列表；keyword 非空时按卖家名包含匹配（不区分大小写）。</summary>
    public IReadOnlyList<MarketListing> ActiveListings(string? keyword = null)
    {
        lock (_gate)
        {
            var all = _store.Active();
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return all;
            }

            return all
                .Where(l => l.SellerName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    /// <summary>某卖家的在售列表。</summary>
    public IReadOnlyList<MarketListing> MyListings(int userId)
    {
        lock (_gate)
        {
            return _store.Active().Where(l => l.SellerUserId == userId).ToList();
        }
    }

    /// <summary>记住下发给该玩家的列表快照，供购买时按下标定位。</summary>
    public void RememberList(int userId, IReadOnlyList<MarketListing> list)
    {
        lock (_gate)
        {
            _lastListByUser[userId] = list;
        }
    }

    /// <summary>上架：从背包扣 1 件（未穿戴优先），建 listing。price 须 &gt;0。</summary>
    public Result Register(PlayerProfile seller, int itemRef, int price)
    {
        if (price <= 0)
        {
            return new Result.Fail("价格无效");
        }

        lock (_gate)
        lock (seller)
        {
            var entry = seller.MutableInventory.FirstOrDefault(
                            e => e.ItemId == itemRef && !e.IsEquipped)
                        ?? seller.Items.ElementAtOrDefault(itemRef);
            if (entry is null)
            {
                return new Result.Fail("背包无此物品");
            }

            var removedIndex = RemoveOne(seller, entry);
            MarketListing? created = null;
            try
            {
                created = _store.Insert(
                    sellerUserId: seller.UserId,
                    sellerName: seller.CharName,
                    itemId: entry.ItemId,
                    price: price,
                    expireAtMs: _nowMs() + ListingDurationMs);
                _players.Save(seller);
            }
            catch
            {
                // 扣物与上架/落库任一失败都把物品放回原位并撤销已建上架，避免凭空消失或复制。
                if (created is not null)
                {
                    _store.TryDeactivate(created.Id);
                }

                RestoreOne(seller, entry, removedIndex);
                throw;
            }

            var listing = created;

            _logger.LogInformation(
                "[Market] 上架 id={ListingId} seller={Seller} item={ItemId} price={Price}",
                listing.Id, seller.CharName, entry.ItemId, price);
            return new Result.Ok(listing);
        }
    }

    /// <summary>下架：仅卖家本人，物品退回背包。</summary>
    public Result StopSelling(PlayerProfile seller, int listingId)
    {
        lock (_gate)
        {
            var listing = _store.ById(listingId);
            if (listing is null || !listing.Active)
            {
                return new Result.Fail("上架不存在");
            }

            if (listing.SellerUserId != seller.UserId)
            {
                return new Result.Fail("不是自己的上架");
            }

            // 原子抢占下架，防止与购买并发时物品既退回又成交。
            if (!_store.TryDeactivate(listingId))
            {
                return new Result.Fail("上架不存在");
            }

            lock (seller)
            {
                var added = new UserItemEntry(ItemId: listing.ItemId);
                seller.MutableInventory.Add(added);
                try
                {
                    _players.Save(seller);
                }
                catch
                {
                    seller.MutableInventory.Remove(added);
                    _store.Reactivate(listingId);
                    throw;
                }
            }

            _logger.LogInformation(
                "[Market] 下架 id={ListingId} seller={Seller}", listingId, seller.CharName);
            return new Result.Ok(listing);
        }
    }

    /// <summary>改价（op330 疑似链）：仅卖家本人。</summary>
    public Result ChangePrice(PlayerProfile seller, int listingId, int newPrice)
    {
        if (newPrice <= 0)
        {
            return new Result.Fail("价格无效");
        }

        lock (_gate)
        {
            var listing = _store.ById(listingId);
            if (listing is null || !listing.Active)
            {
                return new Result.Fail("上架不存在");
            }

            if (listing.SellerUserId != seller.UserId)
            {
                return new Result.Fail("不是自己的上架");
            }

            var updated = _store.UpdatePrice(listingId, newPrice);
            _logger.LogInformation("[Market] 改价 id={ListingId} -> {Price}", listingId, newPrice);
            return new Result.Ok(updated);
        }
    }

    /// <summary>购买：按最近列表下标定位；扣买家 lucci、物品进买家背包、卖家收款（离线亦可）。</summary>
    public Result Buy(PlayerProfile buyer, int listIndex)
    {
        lock (_gate)
        {
            if (!_lastListByUser.TryGetValue(buyer.UserId, out var list))
            {
                return new Result.Fail("无列表上下文");
            }

            if (listIndex < 0 || listIndex >= list.Count)
            {
                return new Result.Fail("下标越界");
            }

            var listing = _store.ById(list[listIndex].Id);
            if (listing is null || !listing.Active)
            {
                return new Result.Fail("已被买走或下架");
            }

            if (listing.SellerUserId == buyer.UserId)
            {
                return new Result.Fail("不能买自己的");
            }

            lock (buyer)
            {
                if (buyer.Lucci < listing.Price)
                {
                    return new Result.Fail("Lucci 不足");
                }

                // 先原子抢占下架再动钱物：抢占失败说明已被他人买走，买家分文不动。
                if (!_store.TryDeactivate(listing.Id))
                {
                    return new Result.Fail("已被买走或下架");
                }

                var sellerProfile = _players.FindByUserId(listing.SellerUserId);
                var added = new UserItemEntry(ItemId: listing.ItemId);
                try
                {
                    buyer.Lucci -= listing.Price;
                    buyer.MutableInventory.Add(added);
                    _players.Save(buyer);
                    if (sellerProfile is not null)
                    {
                        lock (sellerProfile)
                        {
                            sellerProfile.Lucci += listing.Price;
                            _players.Save(sellerProfile);
                        }
                    }
                }
                catch
                {
                    // 跨存储失败补偿：退买家钱物、恢复上架；卖家已收款的极端情形
                    // 只能靠日志人工对账（同进程同库下 Save 失败概率极低）。
                    buyer.MutableInventory.Remove(added);
                    buyer.Lucci += listing.Price;
                    _store.Reactivate(listing.Id);
                    throw;
                }
            }

            _logger.LogInformation(
                "[Market] 成交 id={ListingId} buyer={Buyer} item={ItemId} price={Price}",
                listing.Id, buyer.CharName, listing.ItemId, listing.Price);
            return new Result.Ok(listing);
        }
    }

    /// <summary>从库存扣 1 件，返回原下标（失败回滚定位用）。调用方须持有档案锁。</summary>
    private static int RemoveOne(PlayerProfile profile, UserItemEntry entry)
    {
        var index = profile.MutableInventory.IndexOf(entry);
        if (entry.Count > 1)
        {
            profile.MutableInventory[index] = entry with { Count = entry.Count - 1 };
        }
        else
        {
            profile.MutableInventory.RemoveAt(index);
        }

        return index;
    }

    /// <summary>把 <see cref="RemoveOne"/> 扣掉的 1 件放回。调用方须持有档案锁。</summary>
    private static void RestoreOne(PlayerProfile profile, UserItemEntry entry, int index)
    {
        if (entry.Count > 1 && index >= 0 && index < profile.MutableInventory.Count
            && profile.MutableInventory[index].ItemId == entry.ItemId)
        {
            profile.MutableInventory[index] = entry;
        }
        else if (index >= 0 && index <= profile.MutableInventory.Count)
        {
            profile.MutableInventory.Insert(index, entry);
        }
        else
        {
            profile.MutableInventory.Add(entry);
        }
    }
}
