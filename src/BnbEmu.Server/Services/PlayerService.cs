using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Services;

/// <summary>购买结果状态（对照原 service/PlayerService.kt 的 PurchaseStatus）。</summary>
public enum PurchaseStatus
{
    Success,
    PlayerNotFound,
    InsufficientLucci,
    InsufficientCash,
    UnsupportedCurrency,
    AlreadyOwned,
    AmountLimitExceeded,
}

/// <summary>购买结果：状态 + 购买后余额与入包后该物品数量（失败时余额为当前值）。</summary>
public sealed record PurchaseResult(
    PurchaseStatus Status,
    int Lucci = 0,
    int Cash = 0,
    int ItemCount = 0)
{
    public bool Success => Status == PurchaseStatus.Success;
}

/// <summary>
/// 玩家档案应用服务层（对照原 service/PlayerService.kt）。
///
/// 所有 Handler 对玩家持久化状态（点券、金币、角色、背包、装备、战绩）的读写
/// 均通过本服务进行，避免各处裸改集合。
/// 与原版的差异仅在装配方式：原 object 全局单例 + 静态可变 repository 改为
/// 构造注入实例（由 GameContext 持有），业务语义与落库时机逐项对齐。
/// 档案级互斥沿用原版 synchronized(profile)，即 lock(profile)；
/// 正常业务在 GameExecutor 单线程串行执行，锁主要防 GM HTTP 线程并发改档。
/// </summary>
public sealed class PlayerService
{
    private readonly Func<int, ShopPackageDef?> _packageLookup;
    private readonly ILogger _logger;
    private int _activeUserId = 7215;

    /// <param name="repository">玩家档案仓储（构造注入，替代原静态 PlayerService.repository）。</param>
    /// <param name="packageLookup">套装查询（缺省走 ShopPackageData 静态目录；测试可注入）。</param>
    /// <param name="logger">日志（可空）。</param>
    public PlayerService(
        IPlayerRepository repository,
        Func<int, ShopPackageDef?>? packageLookup = null,
        ILogger<PlayerService>? logger = null)
    {
        Repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _packageLookup = packageLookup ?? ShopPackageData.FindByProdId;
        _logger = logger ?? NullLogger<PlayerService>.Instance;
    }

    /// <summary>底层仓储（GM 控制台列账号等场景直接读仓储，与原版 PlayerService.repository 用法对应）。</summary>
    public IPlayerRepository Repository { get; }

    /// <summary>当前活跃（最近登录/连线）的玩家档案；不存在时按原版回落创建 7215/ffdf。</summary>
    public PlayerProfile ActiveProfile =>
        Repository.FindByUserId(_activeUserId)
        ?? Repository.GetOrCreateByUserId(7215, "ffdf");

    /// <summary>登录或注册：按用户名取/建档案并设为活跃玩家。</summary>
    public PlayerProfile LoginOrRegister(string username)
    {
        var profile = Repository.GetOrCreateByUsername(username);
        _activeUserId = profile.UserId;
        return profile;
    }

    /// <summary>连线绑定：按 userId 取/建档案并设为活跃玩家。</summary>
    public PlayerProfile BindConnection(int userId, string charName = "")
    {
        var profile = Repository.GetOrCreateByUserId(
            userId, string.IsNullOrWhiteSpace(charName) ? "Player" : charName);
        _activeUserId = profile.UserId;
        return profile;
    }

    /// <summary>注册既有档案实例进仓储并落库。</summary>
    public PlayerProfile RegisterProfile(PlayerProfile profile)
    {
        Repository.Save(profile);
        return profile;
    }

    public PlayerProfile? FindByUserId(int userId) => Repository.FindByUserId(userId);

    public PlayerProfile? FindByUsername(string username) => Repository.FindByUsername(username);

    public PlayerProfile? FindByCharName(string charName) => Repository.FindByCharName(charName);

    /// <summary>当前连线绑定的玩家档案（未绑定返回 null）。</summary>
    public PlayerProfile? CurrentPlayer(ClientSession session) =>
        session.PlayerId is { } playerId ? Repository.FindByUserId(playerId) : null;

    /// <summary>当前连线的金币余额；进频道/进商城各自新开连线、尚未绑定玩家时回落默认金币（原 ClientSocket.lucci）。</summary>
    public int LucciOf(ClientSession session) => CurrentPlayer(session)?.Lucci ?? PlayerProfile.DefaultLucci;

    /// <summary>当前连线的点券（NX Cash）余额（原 ClientSocket.cash）。</summary>
    public int CashOf(ClientSession session) => CurrentPlayer(session)?.Cash ?? 0;

    /// <summary>充值点券（NX Cash），返回充值后的余额（封顶 <see cref="PlayerProfile.MaxCash"/>）。</summary>
    public int ChargeCash(int userId, int amount)
    {
        var profile = Repository.GetOrCreateByUserId(userId);
        lock (profile)
        {
            // 用 long 计算避免 cash 接近上限时 amount 过大导致 int 溢出回绕成负数（原版此情形会溢出）。
            profile.Cash = (int)Math.Min((long)profile.Cash + Math.Max(amount, 0), PlayerProfile.MaxCash);
            Repository.Save(profile);
            return profile.Cash;
        }
    }

    /// <summary>充值金币（Lucci），返回充值后的余额（封顶 <see cref="PlayerProfile.MaxLucci"/>）。</summary>
    public int ChargeLucci(int userId, int amount)
    {
        var profile = Repository.GetOrCreateByUserId(userId);
        lock (profile)
        {
            profile.Lucci = (int)Math.Min((long)profile.Lucci + Math.Max(amount, 0), PlayerProfile.MaxLucci);
            Repository.Save(profile);
            return profile.Lucci;
        }
    }

    /// <summary>记录购买物品入包（免费/直接入包便捷入口，走统一的堆叠与去重规则）。</summary>
    public bool BuyItem(int userId, int itemId, int count = 1) =>
        PurchaseItem(
            userId: userId,
            itemId: itemId,
            count: count,
            price: 0,
            currency: ShopCurrency.Lucci).Success;

    /// <summary>按商城目录条目执行完整购买（支持套装展开、校验持有/堆叠上限、扣除 Lucci/Cash、写入或累加背包）。</summary>
    public PurchaseResult PurchaseCatalogItem(int userId, ShopItemEntry entry)
    {
        // 目录 prodId 已重编号为顺序号，套装表按原始 prod_id 索引。
        var package = _packageLookup(entry.OrigProdId);
        if (package is not null)
        {
            return PurchasePackage(userId, entry, package);
        }

        return PurchaseItem(
            userId: userId,
            itemId: entry.ItemId,
            count: entry.Count,
            price: entry.Price,
            currency: entry.Currency,
            stackable: InventoryRules.IsStackableItem(entry.ItemId, fallbackCategory: entry.Category));
    }

    /// <summary>购买套装：扣一次套装价格并将套装内的全部子商品写入/累加背包。</summary>
    private PurchaseResult PurchasePackage(int userId, ShopItemEntry entry, ShopPackageDef package)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return new PurchaseResult(PurchaseStatus.PlayerNotFound);
        }

        var unitPrice = Math.Max(entry.Price, 0);
        lock (profile)
        {
            var inventory = profile.MutableInventory;
            var counts = package.MemberItemIds
                .GroupBy(id => id)
                .Select(g => (MemberId: g.Key, AddCount: g.Count()))
                .ToList();
            var anyGrantable = false;
            foreach (var (memberId, addCount) in counts)
            {
                var stackable = InventoryRules.IsStackableItem(memberId)
                    && !InventoryRules.IsUniqueItem(memberId);
                var existingIdx = inventory.FindIndex(e => e.ItemId == memberId);
                if (stackable)
                {
                    var existingCount = existingIdx != -1 ? inventory[existingIdx].Count : 0;
                    if (existingCount + addCount > InventoryRules.MaxStackCount)
                    {
                        return new PurchaseResult(
                            PurchaseStatus.AmountLimitExceeded, Lucci: profile.Lucci, Cash: profile.Cash);
                    }

                    anyGrantable = true;
                }
                else if (existingIdx == -1)
                {
                    anyGrantable = true;
                }
            }

            if (!anyGrantable)
            {
                return new PurchaseResult(
                    PurchaseStatus.AlreadyOwned, Lucci: profile.Lucci, Cash: profile.Cash);
            }

            var chargeFailure = TryCharge(profile, entry.Currency, unitPrice);
            if (chargeFailure is not null)
            {
                return chargeFailure;
            }

            foreach (var (memberId, addCount) in counts)
            {
                var stackable = InventoryRules.IsStackableItem(memberId)
                    && !InventoryRules.IsUniqueItem(memberId);
                var existingIdx = inventory.FindIndex(e => e.ItemId == memberId);
                if (stackable && existingIdx != -1)
                {
                    inventory[existingIdx] = inventory[existingIdx] with
                    {
                        Count = inventory[existingIdx].Count + addCount,
                    };
                }
                else if (existingIdx == -1)
                {
                    inventory.Add(new UserItemEntry(ItemId: memberId, Count: addCount));
                }
            }

            Repository.Save(profile);
            return new PurchaseResult(
                PurchaseStatus.Success,
                Lucci: profile.Lucci,
                Cash: profile.Cash,
                ItemCount: package.MemberItemIds.Count);
        }
    }

    /// <summary>
    /// 购买物品统一写方法：余额校验、扣款、非堆叠去重、消耗品堆叠。
    /// 扣款与入包在同一档案锁内完成并一次落库（单行 upsert 天然原子）。
    /// </summary>
    /// <param name="stackable">是否可堆叠；null 时按物品分类规则判定（对应原版默认参数）。</param>
    public PurchaseResult PurchaseItem(
        int userId,
        int itemId,
        int count = 1,
        int price = 0,
        ShopCurrency currency = ShopCurrency.Lucci,
        bool? stackable = null)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return new PurchaseResult(PurchaseStatus.PlayerNotFound);
        }

        var grantedCount = Math.Max(count, 1);
        var unitPrice = Math.Max(price, 0);
        var isStackable = stackable ?? InventoryRules.IsStackableItem(itemId);
        lock (profile)
        {
            var inventory = profile.MutableInventory;
            var existingIdx = inventory.FindIndex(e => e.ItemId == itemId);
            var effectiveStackable = isStackable && !InventoryRules.IsUniqueItem(itemId);
            if (!effectiveStackable && existingIdx != -1)
            {
                return new PurchaseResult(
                    PurchaseStatus.AlreadyOwned, Lucci: profile.Lucci, Cash: profile.Cash);
            }

            var existingCount = existingIdx != -1 ? inventory[existingIdx].Count : 0;
            if (effectiveStackable && existingCount + grantedCount > InventoryRules.MaxStackCount)
            {
                return new PurchaseResult(
                    PurchaseStatus.AmountLimitExceeded, Lucci: profile.Lucci, Cash: profile.Cash);
            }

            var chargeFailure = TryCharge(profile, currency, unitPrice);
            if (chargeFailure is not null)
            {
                return chargeFailure;
            }

            int newCount;
            if (effectiveStackable && existingIdx != -1)
            {
                var updated = inventory[existingIdx] with { Count = existingCount + grantedCount };
                inventory[existingIdx] = updated;
                newCount = updated.Count;
            }
            else
            {
                inventory.Add(new UserItemEntry(ItemId: itemId, Count: grantedCount));
                newCount = grantedCount;
            }

            Repository.Save(profile);
            return new PurchaseResult(
                PurchaseStatus.Success,
                Lucci: profile.Lucci,
                Cash: profile.Cash,
                ItemCount: newCount);
        }
    }

    /// <summary>
    /// 扣减背包未穿戴消耗品（喇叭等）：数量不足整单拒绝不误扣；
    /// 成功落库并回剩余数量（扣到 0 删除条目）。
    /// </summary>
    public bool TryConsumeItem(int userId, int itemId, int count, out int remaining)
    {
        remaining = 0;
        if (count <= 0)
        {
            return false;
        }

        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return false;
        }

        lock (profile)
        {
            var inventory = profile.MutableInventory;
            var index = inventory.FindIndex(e => e.ItemId == itemId && !e.IsEquipped);
            if (index < 0 || inventory[index].Count < count)
            {
                remaining = index < 0 ? 0 : inventory[index].Count;
                return false;
            }

            remaining = inventory[index].Count - count;
            if (remaining == 0)
            {
                inventory.RemoveAt(index);
            }
            else
            {
                inventory[index] = inventory[index] with { Count = remaining };
            }

            Repository.Save(profile);
            return true;
        }
    }

    /// <summary>校验余额并扣款；失败返回对应结果（未扣款），成功返回 null。调用方须持有档案锁。</summary>
    private static PurchaseResult? TryCharge(PlayerProfile profile, ShopCurrency currency, int unitPrice)
    {
        switch (currency)
        {
            case ShopCurrency.Lucci:
                if (profile.Lucci < unitPrice)
                {
                    return new PurchaseResult(
                        PurchaseStatus.InsufficientLucci, Lucci: profile.Lucci, Cash: profile.Cash);
                }

                profile.Lucci -= unitPrice;
                return null;
            case ShopCurrency.Cash:
                if (profile.Cash < unitPrice)
                {
                    return new PurchaseResult(
                        PurchaseStatus.InsufficientCash, Lucci: profile.Lucci, Cash: profile.Cash);
                }

                profile.Cash -= unitPrice;
                return null;
            default:
                return new PurchaseResult(
                    PurchaseStatus.UnsupportedCurrency, Lucci: profile.Lucci, Cash: profile.Cash);
        }
    }

    /// <summary>统一应用客户端 C→S op 273 上报的装备穿脱与背包同步变更。</summary>
    public EquipChangeResult ApplyEquipChange(int userId, IReadOnlyList<EquipChangeEntry> changes)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return new EquipChangeResult(
                BagChanged: false,
                EquipChanged: false,
                UnequippedSlots: [],
                AddedToBag: new HashSet<int>(),
                RemovedFromBag: new HashSet<int>());
        }

        lock (profile)
        {
            var bagChanged = false;
            var equipChanged = false;
            var unequippedSlots = new List<(int EquipSlot, int ItemId)>();
            var addedToBag = new HashSet<int>();
            var removedFromBag = new HashSet<int>();
            var inventory = profile.MutableInventory;

            // Fish: 同批 (装备槽,item)+(255,item) 装备胜出与顺序无关，先剔除被装备的 255 条目。
            var equippedIds = changes
                .Where(c => c.EquipSlot != EquipSlot.Bag && c.ItemId != 0)
                .Select(c => c.ItemId)
                .ToHashSet();
            foreach (var change in changes.Where(
                         c => !(c.EquipSlot == EquipSlot.Bag && equippedIds.Contains(c.ItemId))))
            {
                if (change.ItemId == 0)
                {
                    continue;
                }

                if (change.EquipSlot == EquipSlot.Bag)
                {
                    var equippedIdx = inventory.FindIndex(
                        e => e.ItemId == change.ItemId && e.IsEquipped);
                    if (equippedIdx != -1)
                    {
                        var oldSlot = inventory[equippedIdx].EquipSlot!.Value;
                        inventory[equippedIdx] = inventory[equippedIdx] with { EquipSlot = null };
                        unequippedSlots.Add((oldSlot, change.ItemId));
                        addedToBag.Add(change.ItemId);
                        equipChanged = true;
                        bagChanged = true;
                    }
                    else if (!inventory.Any(e => e.ItemId == change.ItemId && !e.IsEquipped))
                    {
                        inventory.Add(new UserItemEntry(ItemId: change.ItemId, EquipSlot: null));
                        addedToBag.Add(change.ItemId);
                        bagChanged = true;
                    }
                }
                else
                {
                    // 若目标槽位已有其他物品，先退回背包。
                    for (var i = 0; i < inventory.Count; i++)
                    {
                        if (inventory[i].EquipSlot == change.EquipSlot
                            && inventory[i].ItemId != change.ItemId)
                        {
                            inventory[i] = inventory[i] with { EquipSlot = null };
                            bagChanged = true;
                        }
                    }

                    var targetIdx = inventory.FindIndex(
                        e => e.EquipSlot == change.EquipSlot || e.ItemId == change.ItemId);
                    if (targetIdx != -1)
                    {
                        var existing = inventory[targetIdx];
                        if (!existing.IsEquipped)
                        {
                            removedFromBag.Add(change.ItemId);
                            bagChanged = true;
                        }

                        inventory[targetIdx] = existing with
                        {
                            ItemId = change.ItemId,
                            EquipSlot = change.EquipSlot,
                        };
                    }
                    else
                    {
                        inventory.Add(new UserItemEntry(
                            ItemId: change.ItemId, EquipSlot: change.EquipSlot));
                    }

                    equipChanged = true;
                }
            }

            if (bagChanged || equipChanged)
            {
                Repository.Save(profile);
            }

            return new EquipChangeResult(
                BagChanged: bagChanged,
                EquipChanged: equipChanged,
                UnequippedSlots: unequippedSlots,
                AddedToBag: addedToBag,
                RemovedFromBag: removedFromBag);
        }
    }

    /// <summary>
    /// 保存 MyPage 提交的个人资料（C→S op 65）：昵称、性别（0=男 1=女）、
    /// 个人介绍、个人信息公开开关、生日、情侣/单身宣言 A。
    /// 昵称校验对齐客户端提交前检查（CA.exe sub_5DFC72：昵称长度 1..12，
    /// 介绍长度上限 90）；重名（不区分大小写、排除本人）拒绝，
    /// 避免按名查找串号。任一校验失败整单不落库，返回 false。
    /// </summary>
    public bool UpdateProfileInfo(
        int userId,
        string nickname,
        int gender,
        string motto,
        bool profilePublic,
        string birthday,
        string coupleNotice)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return false;
        }

        var name = nickname.Trim();
        if (name.Length is < 1 or > 12 || motto.Length > 90 ||
            birthday.Length > 64 || coupleNotice.Length > 256)
        {
            return false;
        }

        var existing = Repository.FindByCharName(name);
        if (existing is not null && existing.UserId != userId)
        {
            return false;
        }

        lock (profile)
        {
            profile.CharName = name;
            profile.Gender = gender != 0 ? 1 : 0;
            profile.Motto = motto;
            profile.ProfilePublic = profilePublic;
            profile.Birthday = birthday;
            profile.CoupleNotice = coupleNotice;
            Repository.Save(profile);
            return true;
        }
    }

    /// <summary>保存情侣共同留言 B（C→S op 291，op65 后条件补发）。</summary>
    public bool UpdateCoupleMessage(int userId, string coupleMessage)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null || coupleMessage.Length > 256)
        {
            return false;
        }

        lock (profile)
        {
            profile.CoupleMessage = coupleMessage;
            Repository.Save(profile);
            return true;
        }
    }

    /// <summary>统一写入当前选中角色。</summary>
    public PlayerProfile? SelectBomber(int userId, int bomber)
    {
        var profile = Repository.FindByUserId(userId);
        if (profile is null)
        {
            return null;
        }

        lock (profile)
        {
            profile.Bomber = bomber;
            Repository.Save(profile);
            return profile;
        }
    }

    /// <summary>对局结算写回玩家档案（胜/负/平、金币、经验与升级）。</summary>
    public PlayerProfile? SettleMatch(
        int userId,
        bool won,
        bool draw,
        int expGained,
        int lucciGained,
        int maxExpPerLevel = 1000)
    {
        var profile = Repository.FindByUserId(userId);
        return profile is null
            ? null
            : SettleMatch(profile, won, draw, expGained, lucciGained, maxExpPerLevel);
    }

    /// <summary>
    /// 对局结算写回指定档案实例。
    /// 若该玩家存在于仓储中会同步落盘（Bot 虚拟档案不在仓储中，不落盘）。
    /// </summary>
    public PlayerProfile SettleMatch(
        PlayerProfile profile,
        bool won,
        bool draw,
        int expGained,
        int lucciGained,
        int maxExpPerLevel = 1000)
    {
        if (maxExpPerLevel < 1)
        {
            // 原版此处会死循环；明确报错而非挂死结算线程。
            throw new ArgumentOutOfRangeException(
                nameof(maxExpPerLevel), maxExpPerLevel, "每级经验上限必须为正数");
        }

        lock (profile)
        {
            if (draw)
            {
                profile.Draw += 1;
            }
            else if (won)
            {
                profile.Win += 1;
            }
            else
            {
                profile.Lose += 1;
            }

            profile.Lucci += Math.Max(lucciGained, 0);
            var totalExp = profile.Exp + Math.Max(expGained, 0);
            while (totalExp >= maxExpPerLevel)
            {
                totalExp -= maxExpPerLevel;
                profile.Level += 1;
            }

            profile.Exp = totalExp;
            if (Repository.FindByUserId(profile.UserId) is not null)
            {
                Repository.Save(profile);
            }

            return profile;
        }
    }

    /// <summary>优雅停机：刷盘并关闭玩家档案仓储（失败只记日志，不阻断停机流程，与原版一致）。</summary>
    public void Shutdown()
    {
        try
        {
            Repository.Flush();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[PlayerService] 刷新档案仓储失败：{Message}", ex.Message);
        }

        try
        {
            Repository.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[PlayerService] 关闭档案仓储失败：{Message}", ex.Message);
        }
    }
}
