using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Gm;

/// <summary>GM 房间状态摘要（对应原 LobbyRooms 的 RoomEntry 快照在 GM 响应中的字段）。</summary>
public sealed record GmRoomSummary(
    int RoomId,
    string Name,
    int Handle,
    int Players,
    int MaxPlayers,
    bool IsPlaying,
    int SessionType,
    int MapId,
    bool HasPassword);

/// <summary>
/// GM 控制台与在线游戏状态之间的钩子（组合根装配时注入真实实现）。
/// 原版 GmService 直接读全局 ClientSocket.connectedClients() / LobbyRooms 并下发协议包；
/// .NET 版消除全局状态后，这些在线同步动作收敛到本钩子集：
/// - <see cref="OnlineUserIds"/>：当前在线 userId 集合；
/// - <see cref="Rooms"/>：大厅房间快照；
/// - <see cref="SyncGold"/>：改金币后给在线玩家下发 op122（UserDynamicInfoValue），返回是否已同步；
/// - <see cref="SyncLevel"/>：改等级后下发 op20 快照（UserDynamicInfo），返回是否已同步；
/// - <see cref="SyncInventory"/>：改物品后下发 op413→op198→op413 全量重建（与进频道握手同序），返回是否已同步；
/// - <see cref="BroadcastNotice"/>：向全部在线连线广播系统公告（op21，发送者 "//"，高亮），返回送达人数。
/// 缺省全部为无在线玩家的空实现，GM 改档仍落库，响应 synced=false 注明需重登刷新（与原版语义一致）。
/// </summary>
public sealed class GmOnlineHooks
{
    public Func<IReadOnlyCollection<int>> OnlineUserIds { get; init; } = () => [];

    public Func<IReadOnlyList<GmRoomSummary>> Rooms { get; init; } = () => [];

    public Func<PlayerProfile, bool> SyncGold { get; init; } = _ => false;

    /// <summary>改 Cash 后下发 op201 CashBalance（与购买/充值同包）。</summary>
    public Func<PlayerProfile, bool> SyncCash { get; init; } = _ => false;

    public Func<PlayerProfile, bool> SyncLevel { get; init; } = _ => false;

    /// <summary>改当前角色后下发 op20 档案快照（Bomber 字段）；房间内外观另广播 op100。</summary>
    public Func<PlayerProfile, bool> SyncCharacter { get; init; } = _ => false;

    public Func<PlayerProfile, bool> SyncInventory { get; init; } = _ => false;

    public Func<string, int> BroadcastNotice { get; init; } = _ => 0;
}

/// <summary>
/// GM 控制台业务层（对照原 gm/GmService.kt）。
/// API 形态借鉴 wxmxdh/PopTag feat/launcher-gm-characters-maps-gmt9 的 GmService，
/// 数据层适配本项目 PlayerProfile / IPlayerRepository / 大厅房间快照。
///
/// 在线同步：改金币下发 op122、改等级下发 op20 快照、改物品下发
/// op413→op198→op413 全量重建（与进频道握手同序），具体下发经 <see cref="GmOnlineHooks"/> 注入。
/// 玩家不在大厅/房间舞台时包可能被客户端忽略，响应里 synced=false 注明需重登/回大厅刷新。
/// 与原版的差异仅在装配：原 object 全局单例改为构造注入实例。
/// </summary>
public sealed class GmService
{
    /// <summary>背包扩容类物品 id（清背包 keepExpansion 时保留）。</summary>
    private const int BagExpansionItemId = 10007;

    private readonly PlayerService _players;
    private readonly GmOnlineHooks _hooks;
    private readonly Func<IReadOnlyList<ItemDefEntry>> _itemDefsLoader;
    private readonly ILogger _logger;
    private readonly object _itemDefsGate = new();
    private IReadOnlyList<ItemDefEntry>? _itemDefs;
    private IReadOnlyDictionary<int, string>? _itemNameById;

    /// <param name="players">玩家服务（构造注入，替代原静态 PlayerService）。</param>
    /// <param name="hooks">在线同步钩子（缺省无在线玩家）。</param>
    /// <param name="itemDefsLoader">物品定义加载器（缺省走 ItemDefCatalog 基础表；测试可注入）。</param>
    /// <param name="logger">日志（可空）。</param>
    public GmService(
        PlayerService players,
        GmOnlineHooks? hooks = null,
        Func<IReadOnlyList<ItemDefEntry>>? itemDefsLoader = null,
        ILogger<GmService>? logger = null)
    {
        _players = players ?? throw new ArgumentNullException(nameof(players));
        _hooks = hooks ?? new GmOnlineHooks();
        _itemDefsLoader = itemDefsLoader ?? ItemDefCatalog.LoadBaseItems;
        _logger = logger ?? NullLogger<GmService>.Instance;
    }

    private bool ItemDefsLoaded
    {
        get
        {
            lock (_itemDefsGate)
            {
                return _itemDefs is not null;
            }
        }
    }

    private IReadOnlyList<ItemDefEntry> ItemDefs
    {
        get
        {
            lock (_itemDefsGate)
            {
                if (_itemDefs is null)
                {
                    try
                    {
                        _itemDefs = _itemDefsLoader();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning("[GM] 物品定义载入失败：{Message}", ex.Message);
                        _itemDefs = [];
                    }

                    _itemNameById = _itemDefs
                        .GroupBy(e => e.ItemId)
                        .ToDictionary(g => g.Key, g => g.First().Name);
                }

                return _itemDefs;
            }
        }
    }

    private IReadOnlyDictionary<int, string> ItemNameById
    {
        get
        {
            _ = ItemDefs;
            lock (_itemDefsGate)
            {
                return _itemNameById!;
            }
        }
    }

    public Dictionary<string, object?> GetStatus() => new()
    {
        ["ok"] = true,
        ["accounts"] = _players.Repository.ListAll().Count,
        ["online"] = _hooks.OnlineUserIds().Count,
        ["rooms"] = _hooks.Rooms().Count,
        // 不为 status 触发 7329 条物品定义载入；搜索时才懒加载，未载入时为 -1（与原版一致）。
        ["items"] = ItemDefsLoaded ? ItemDefs.Count : -1,
    };

    public List<Dictionary<string, object?>> ListAccounts()
    {
        var online = _hooks.OnlineUserIds().ToHashSet();
        return _players.Repository.ListAll()
            .Select(p => AccountSummary(p, online))
            .ToList();
    }

    public Dictionary<string, object?> GetAccountDetail(string key)
    {
        var profile = Resolve(key);
        var online = _hooks.OnlineUserIds().ToHashSet();
        var result = AccountSummary(profile, online);
        result["ok"] = true;
        result["motto"] = profile.Motto;
        result["favorite"] = profile.Favorite;
        result["win"] = profile.Win;
        result["draw"] = profile.Draw;
        result["lose"] = profile.Lose;
        result["bomberName"] = CharacterName(profile.Bomber);
        result["characters"] = Enum.GetValues<CharacterType>()
            .OrderBy(value => (int)value)
            .Select(value => (object?)new Dictionary<string, object?>
            {
                ["value"] = (int)value,
                ["name"] = CharacterName((int)value),
            })
            .ToList();
        var defsById = ItemDefs.GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.First());
        lock (profile)
        {
            result["inventory"] = profile.Inventory.Select(e =>
            {
                defsById.TryGetValue(e.ItemId, out var def);
                var category = def?.Category ?? -1;
                var group = category < 0 ? 0 : InventoryRules.EquipGroupOfCategory(category);
                return (object?)new Dictionary<string, object?>
                {
                    ["itemId"] = e.ItemId,
                    ["name"] = def?.Name ?? "",
                    ["category"] = category,
                    ["count"] = e.Count,
                    ["equipSlot"] = e.EquipSlot,
                    ["equipped"] = e.IsEquipped,
                    ["equipGroup"] = group,
                    ["equipGroupName"] = EquipGroupName(group),
                    ["subSlot"] = e.IsEquipped
                        ? e.EquipSlot!.Value % InventoryRules.EquipSlotsPerGroup
                        : null,
                    // 建议穿戴槽位：仅子槽公式已查清的分类给出，其余为 null（须显式指定槽位）。
                    ["suggestedEquipSlot"] = group > 0 && def is not null
                        && DefaultSubSlot(def) is { } subSlot
                        ? group * InventoryRules.EquipSlotsPerGroup + subSlot
                        : null,
                    ["expireAt"] = e.ExpireAt,
                    ["arg1"] = e.Arg1,
                    ["imageUrl"] = $"/api/shop/image?itemId={e.ItemId}&cat={category}",
                };
            }).ToList();
        }

        return result;
    }

    public Dictionary<string, object?> SetGold(string key, int gold)
    {
        var profile = Resolve(key);
        lock (profile)
        {
            profile.Lucci = Math.Clamp(gold, 0, PlayerProfile.MaxLucci);
            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncGold(profile));
        _logger.LogInformation(
            "[GM] 改金币 {Username}({UserId}) -> {Lucci} synced={Synced}",
            profile.Username, profile.UserId, profile.Lucci, synced);
        return Result(profile, synced, $"金币已改为 {profile.Lucci}");
    }

    public Dictionary<string, object?> SetLevel(string key, int level, int expRemainder)
    {
        var profile = Resolve(key);
        lock (profile)
        {
            profile.Level = Math.Clamp(level, 1, 99);
            profile.Exp = Math.Max(expRemainder, 0);
            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncLevel(profile));
        _logger.LogInformation(
            "[GM] 改等级 {Username}({UserId}) -> Lv{Level} exp={Exp} synced={Synced}",
            profile.Username, profile.UserId, profile.Level, profile.Exp, synced);
        return Result(profile, synced, $"等级已改为 {profile.Level}");
    }

    /// <summary>改点券 Cash（钳制 0..MaxCash），在线下发 op201 同步。</summary>
    public Dictionary<string, object?> SetCash(string key, int cash)
    {
        var profile = Resolve(key);
        lock (profile)
        {
            profile.Cash = Math.Clamp(cash, 0, PlayerProfile.MaxCash);
            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncCash(profile));
        _logger.LogInformation(
            "[GM] 改点券 {Username}({UserId}) -> {Cash} synced={Synced}",
            profile.Username, profile.UserId, profile.Cash, synced);
        var result = Result(profile, synced, $"点券已改为 {profile.Cash}");
        result["cash"] = profile.Cash;
        return result;
    }

    /// <summary>改当前角色（bomber 须为 CharacterType 定义值 0..31），在线下发 op20 快照同步。</summary>
    public Dictionary<string, object?> SetCharacter(string key, int bomber)
    {
        if (!Enum.IsDefined(typeof(CharacterType), bomber))
        {
            throw new ArgumentException($"角色编号不合法：{bomber}（须为 CharacterType 定义值）");
        }

        var profile = Resolve(key);
        lock (profile)
        {
            profile.Bomber = bomber;
            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncCharacter(profile));
        _logger.LogInformation(
            "[GM] 改角色 {Username}({UserId}) -> {Bomber}({Name}) synced={Synced}",
            profile.Username, profile.UserId, bomber, CharacterName(bomber), synced);
        var result = Result(profile, synced, $"当前角色已改为 {CharacterName(bomber)}");
        result["bomber"] = profile.Bomber;
        result["bomberName"] = CharacterName(profile.Bomber);
        return result;
    }

    /// <summary>改背包物品数量（未穿戴条目）；count=0 删除该条目，上限 MaxStackCount。</summary>
    public Dictionary<string, object?> SetItemCount(string key, int itemId, int count)
    {
        if (itemId <= 0)
        {
            throw new ArgumentException("itemId 必须为正数");
        }

        if (count < 0 || count > InventoryRules.MaxStackCount)
        {
            throw new ArgumentException(
                $"数量必须在 0~{InventoryRules.MaxStackCount} 之间，实得 {count}");
        }

        var profile = Resolve(key);
        lock (profile)
        {
            var inventory = profile.MutableInventory;
            var index = inventory.FindIndex(e => e.ItemId == itemId && !e.IsEquipped);
            if (index < 0)
            {
                throw new ArgumentException($"背包里没有未穿戴的物品 {itemId}（已穿戴请先卸下）");
            }

            if (count == 0)
            {
                inventory.RemoveAt(index);
            }
            else
            {
                inventory[index] = inventory[index] with { Count = count };
            }

            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 改数量 {Username}({UserId}) item={ItemId} -> {Count} synced={Synced}",
            profile.Username, profile.UserId, itemId, count, synced);
        var result = Result(profile, synced, $"物品 {itemId} 数量已改为 {count}");
        result["itemCount"] = count;
        return result;
    }

    /// <summary>
    /// 从背包穿戴物品到复合槽位：校验持有（背包未穿戴条目）与槽位大类
    /// 与物品分类映射一致后，复用 PlayerService.ApplyEquipChange（冲突物品自动退回背包）。
    /// equipSlot 为 null 时用建议槽位（大类×24+默认子槽，待实机校准）。
    /// </summary>
    public Dictionary<string, object?> EquipItem(string key, int itemId, int? equipSlot)
    {
        if (itemId <= 0)
        {
            throw new ArgumentException("itemId 必须为正数");
        }

        var profile = Resolve(key);
        var def = ItemDefs.FirstOrDefault(e => e.ItemId == itemId)
                  ?? throw new ArgumentException($"物品定义不存在：{itemId}");
        var group = InventoryRules.EquipGroupOfCategory(def.Category);
        if (group <= 0)
        {
            throw new ArgumentException(
                $"物品 {itemId}（分类 {def.Category}）不可穿戴");
        }

        var slot = equipSlot ?? (DefaultSubSlot(def) is { } subSlot
            ? group * InventoryRules.EquipSlotsPerGroup + subSlot
            : throw new ArgumentException(
                $"物品 {itemId}（分类 {def.Category}）子槽公式未查清，请显式指定复合槽位 equipSlot")); 
        if (slot / InventoryRules.EquipSlotsPerGroup != group
            || slot % InventoryRules.EquipSlotsPerGroup < 0)
        {
            throw new ArgumentException(
                $"槽位 {slot} 与物品大类 {group} 不符（合法区间 " +
                $"{group * InventoryRules.EquipSlotsPerGroup}~" +
                $"{group * InventoryRules.EquipSlotsPerGroup + InventoryRules.EquipSlotsPerGroup - 1}）");
        }

        lock (profile)
        {
            if (!profile.Inventory.Any(e => e.ItemId == itemId && !e.IsEquipped))
            {
                throw new ArgumentException($"背包里没有未穿戴的物品 {itemId}，不能穿戴");
            }
        }

        var change = _players.ApplyEquipChange(
            profile.UserId, [new EquipChangeEntry(slot, itemId)]);
        var synced = SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 穿戴 {Username}({UserId}) item={ItemId} slot={Slot} changed={Changed} synced={Synced}",
            profile.Username, profile.UserId, itemId, slot, change.EquipChanged, synced);
        var result = Result(profile, synced, $"已穿戴 {def.Name} 到槽位 {slot}");
        result["equipSlot"] = slot;
        return result;
    }

    /// <summary>卸下已穿戴物品到背包（复用 ApplyEquipChange 的背包伪槽位路径）。</summary>
    public Dictionary<string, object?> UnequipItem(string key, int itemId)
    {
        if (itemId <= 0)
        {
            throw new ArgumentException("itemId 必须为正数");
        }

        var profile = Resolve(key);
        lock (profile)
        {
            if (!profile.HasEquippedItem(itemId))
            {
                throw new ArgumentException($"物品 {itemId} 未穿戴，不能卸下");
            }
        }

        var change = _players.ApplyEquipChange(
            profile.UserId, [new EquipChangeEntry(EquipSlot.Bag, itemId)]);
        var synced = SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 卸下 {Username}({UserId}) item={ItemId} changed={Changed} synced={Synced}",
            profile.Username, profile.UserId, itemId, change.EquipChanged, synced);
        return Result(profile, synced, $"已卸下物品 {itemId} 到背包");
    }

    /// <summary>角色中文名（CharacterType 注释名，未知值保留编号）。</summary>
    public static string CharacterName(int bomber) => bomber switch
    {
        0 => "皮蛋", 1 => "黑妞", 2 => "小强", 3 => "葱头", 4 => "蓝蓝",
        5 => "宝宝", 6 => "小乖", 7 => "胖墩", 8 => "月野兔", 9 => "小忽",
        10 => "蓝妹妹", 11 => "墩小爷", 12 => "超级小乖", 13 => "超级小乖1",
        14 => "皮蛋超人", 15 => "超级月野兔", 16 => "洋葱妹妹", 17 => "超级小强",
        18 => "超级黑妞", 19 => "雷", 20 => "僵尸NPC1", 21 => "僵尸NPC2",
        22 => "僵尸NPC3", 23 => "僵尸NPC4", 24 => "NPC5", 25 => "超级小忽",
        26 => "露西", 27 => "超级雷", 28 => "超级露西", 29 => "超级洋葱妹妹",
        30 => "海盗船长（待真机确认）", 31 => "圣诞老人（待真机确认）",
        _ => $"角色{bomber}",
    };

    /// <summary>装备大类中文名（与 ChangeEquipHandler 日志命名一致，5 类为纸娃娃）。</summary>
    public static string EquipGroupName(int group) => group switch
    {
        4 => "情侣/戒指",
        5 => "纸娃娃",
        6 => "进阶卡",
        7 => "卡牌/道具",
        8 => "表情/动作",
        9 => "装扮/背景",
        10 => "特效/水泡",
        _ => group > 0 ? $"大类{group}" : "不可穿戴",
    };

    // 已查清的子槽公式（其余分类未查清返回 null，不编公式）：
    // 水泡皮肤大类10子槽9（0xF9）；进阶卡子槽=targetCharId（2082 为 4，StarterKit 148）；
    // 装扮背景 cat10 子槽=targetCharId+3（客户端 sub_6580F2）；名牌 cat18 子槽 0（样本 2441）。
    private static int? DefaultSubSlot(ItemDefEntry def) => def.Category switch
    {
        ItemCategory.Bomb => 9,
        ItemCategory.AdvanceCard => def.TargetCharId,
        10 => def.TargetCharId + 3,
        18 => 0,
        _ => null,
    };

    /// <summary>mode=add 累加（受堆叠/唯一规则），mode=set 直接设数量。</summary>
    public Dictionary<string, object?> GiveItem(string key, int itemId, int count, string mode)
    {
        if (itemId <= 0)
        {
            throw new ArgumentException("itemId 必须为正数");
        }

        var profile = Resolve(key);
        var amount = Math.Max(count, 1);
        int newCount;
        lock (profile)
        {
            var inventory = profile.MutableInventory;
            var index = inventory.FindIndex(e => e.ItemId == itemId && !e.IsEquipped);
            if (string.Equals(mode, "set", StringComparison.OrdinalIgnoreCase))
            {
                if (index >= 0)
                {
                    inventory[index] = inventory[index] with { Count = amount };
                }
                else
                {
                    inventory.Add(new UserItemEntry(ItemId: itemId, Count: amount));
                }

                newCount = amount;
            }
            else if (index >= 0
                     && InventoryRules.IsStackableItem(itemId)
                     && !InventoryRules.IsUniqueItem(itemId))
            {
                var merged = Math.Min(inventory[index].Count + amount, InventoryRules.MaxStackCount);
                inventory[index] = inventory[index] with { Count = merged };
                newCount = merged;
            }
            else if (index >= 0 || profile.HasItem(itemId))
            {
                // 不可堆叠/唯一物品已拥有：不重复发。
                newCount = inventory.FirstOrDefault(e => e.ItemId == itemId)?.Count ?? 1;
            }
            else
            {
                inventory.Add(new UserItemEntry(ItemId: itemId, Count: amount));
                newCount = amount;
            }

            _players.Repository.Save(profile);
        }

        var synced = SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 发物品 {Username}({UserId}) item={ItemId} x{Amount} -> {NewCount} synced={Synced}",
            profile.Username, profile.UserId, itemId, amount, newCount, synced);
        var result = Result(profile, synced, $"已发放物品 {itemId}，当前数量 {newCount}");
        result["itemCount"] = newCount;
        return result;
    }

    public Dictionary<string, object?> DeleteItem(string key, int itemId)
    {
        var profile = Resolve(key);
        bool removed;
        lock (profile)
        {
            removed = profile.MutableInventory.RemoveAll(e => e.ItemId == itemId) > 0;
            if (removed)
            {
                _players.Repository.Save(profile);
            }
        }

        var synced = removed && SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 删物品 {Username}({UserId}) item={ItemId} removed={Removed} synced={Synced}",
            profile.Username, profile.UserId, itemId, removed, synced);
        return Result(profile, synced, removed ? $"已删除物品 {itemId}" : $"背包里没有物品 {itemId}");
    }

    /// <summary>清背包：保留已穿戴装备；keepExpansion 时保留背包扩容类物品（10007）。</summary>
    public Dictionary<string, object?> ClearBag(string key, bool keepExpansion)
    {
        var profile = Resolve(key);
        int removed;
        lock (profile)
        {
            // keepExpansion 保留背包等级标记 10007 与真背包扩容 20069（旧实现只留前者会误删扩容）。
            removed = profile.MutableInventory.RemoveAll(e =>
                !e.IsEquipped
                && !(keepExpansion && e.ItemId is BagExpansionItemId or 20069));
            if (removed > 0)
            {
                _players.Repository.Save(profile);
            }
        }

        var synced = SyncSafely(() => _hooks.SyncInventory(profile));
        _logger.LogInformation(
            "[GM] 清背包 {Username}({UserId}) removed={Removed} keepExpansion={KeepExpansion} synced={Synced}",
            profile.Username, profile.UserId, removed, keepExpansion, synced);
        return Result(profile, synced, $"已清除背包物品 {removed} 件（装备保留）");
    }

    public Dictionary<string, object?> SearchItems(string q, int cat, bool shopOnly, int page, int size)
    {
        var needle = q.Trim().ToLowerInvariant();
        var filtered = ItemDefs.Where(e =>
            (cat < 0 || e.Category == cat)
            && (needle.Length == 0
                || e.ItemId.ToString() == needle
                || e.Name.ToLowerInvariant().Contains(needle))).ToList();
        var pageSize = Math.Clamp(size, 1, 200);
        var pageNo = Math.Max(page, 1);
        var slice = filtered.Skip((pageNo - 1) * pageSize).Take(pageSize);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["total"] = filtered.Count,
            ["page"] = pageNo,
            ["size"] = pageSize,
            // shopOnly 本项目物品定义无商城标记，暂忽略（与参考版差异，与原版一致）。
            ["items"] = slice.Select(e => (object?)new Dictionary<string, object?>
            {
                ["itemId"] = e.ItemId,
                ["name"] = e.Name,
                ["category"] = e.Category,
                ["desc"] = e.Desc,
                ["targetCharId"] = e.TargetCharId,
            }).ToList(),
        };
    }

    public Dictionary<string, object?> GetRoomState() => new()
    {
        ["ok"] = true,
        ["online"] = _hooks.OnlineUserIds().Count,
        ["rooms"] = _hooks.Rooms().Select(e => (object?)new Dictionary<string, object?>
        {
            ["roomId"] = e.RoomId,
            ["name"] = e.Name,
            ["handle"] = e.Handle,
            ["players"] = e.Players,
            ["maxPlayers"] = e.MaxPlayers,
            ["isPlaying"] = e.IsPlaying,
            ["sessionType"] = e.SessionType,
            ["mapId"] = e.MapId,
            ["hasPassword"] = e.HasPassword,
        }).ToList(),
    };

    public Dictionary<string, object?> BroadcastNotice(string message)
    {
        var text = message.Trim();
        if (text.Length == 0)
        {
            throw new ArgumentException("公告内容不能为空");
        }

        var sent = _hooks.BroadcastNotice(text);
        // 日志脱敏：只记送达人数与长度，不记公告正文（原版记正文，此处收紧）。
        _logger.LogInformation("[GM] 广播公告 -> {Sent} 人（{Length} 字）", sent, text.Length);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["sent"] = sent,
            ["message"] = $"已广播给 {sent} 位在线玩家",
        };
    }

    private PlayerProfile Resolve(string key)
    {
        var trimmed = key.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("accountKey 不能为空");
        }

        var repo = _players.Repository;
        var found = (int.TryParse(trimmed, out var userId) ? repo.FindByUserId(userId) : null)
                    ?? repo.FindByUsername(trimmed)
                    ?? repo.FindByCharName(trimmed);
        return found ?? throw new ArgumentException($"账号不存在: {trimmed}");
    }

    private static Dictionary<string, object?> AccountSummary(
        PlayerProfile profile, HashSet<int> online)
    {
        int itemCount;
        lock (profile)
        {
            itemCount = profile.Inventory.Count;
        }

        return new Dictionary<string, object?>
        {
            ["accountKey"] = profile.Username,
            ["userId"] = profile.UserId,
            ["username"] = profile.Username,
            ["charName"] = profile.CharName,
            ["level"] = profile.Level,
            ["exp"] = profile.Exp,
            ["gold"] = profile.Lucci,
            ["cash"] = profile.Cash,
            ["bomber"] = profile.Bomber,
            ["online"] = online.Contains(profile.UserId),
            ["itemCount"] = itemCount,
        };
    }

    private static Dictionary<string, object?> Result(
        PlayerProfile profile, bool synced, string message) => new()
    {
        ["ok"] = true,
        ["accountKey"] = profile.Username,
        ["userId"] = profile.UserId,
        ["gold"] = profile.Lucci,
        ["level"] = profile.Level,
        ["synced"] = synced,
        ["message"] = synced ? message : $"{message}（玩家不在线或舞台未刷新，重登后生效）",
    };

    /// <summary>在线同步失败不影响已落库的改档结果（原版 runCatching 逐连线吞异常），只记日志并报未同步。</summary>
    private bool SyncSafely(Func<bool> sync)
    {
        try
        {
            return sync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[GM] 在线同步失败：{Message}", ex.Message);
            return false;
        }
    }
}
