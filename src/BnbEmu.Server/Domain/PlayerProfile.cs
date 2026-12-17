using System;
using System.Collections.Generic;
using System.Linq;

namespace BnbEmu.Server.Domain;

// 玩家库存条目（背包与已穿戴装备共用同一条目类型，单一事实源）。
// 持久化形状（旧 bnb.db 的 inventory_json.items[]，字段名与原版 PersistedItemEntry 一致）：
//   { "itemId": int, "count": int=1, "equipSlot": int|null, "expireAt": long|null, "arg1": int=0 }
// EquipSlot == null 表示在背包中；非空表示已穿戴在对应复合槽位（EquipSlot.Bag=0xFF 为背包伪槽位）。
// ExpireAt 原版未注明单位，持久化层原样透传，不要擅自解释。
public sealed record UserItemEntry(
    int ItemId,
    int Count = 1,
    int? EquipSlot = null,
    long? ExpireAt = null,
    int Arg1 = 0)
{
    public bool IsEquipped =>
        EquipSlot is not null && EquipSlot.Value != global::BnbEmu.Server.Domain.EquipSlot.Bag;
}

// 一次换装请求里的一条（复合槽位 → itemId）。
public sealed record EquipChangeEntry(
    int EquipSlot,
    int ItemId);

// 换装结果。UnequippedSlots 每项为 (复合槽位, 被卸下的 itemId)。
public sealed record EquipChangeResult(
    bool BagChanged,
    bool EquipChanged,
    IReadOnlyList<(int EquipSlot, int ItemId)> UnequippedSlots,
    IReadOnlySet<int> AddedToBag,
    IReadOnlySet<int> RemovedFromBag);

// 玩家档案（持久化聚合根，单一事实源）。
//
// 与网络连接完全解耦：不管客户端开登录连接、频道连接还是商城连接，
// 均通过 UserId 读写同一份档案。
//
// 持久化形状（旧 bnb.db 的 players 表逐列对应，见原 SqlitePlayerRepository.PlayersTable）：
//   user_id / username / username_key(小写唯一键) / char_name / level / exp / lucci / cash /
//   win / draw / lose / motto / favorite / bomber / inventory_json / updated_at
// inventory_json = { "schemaVersion": 1, "items": [ UserItemEntry... ] }。
//
// 线程安全：本类本身不加锁，与原版一致；所有业务经 GameExecutor 单线程串行执行
//（对应原单 EventLoop 语义），跨线程直接改档案属于调用方错误。
public sealed class PlayerProfile
{
    // 模拟器初始默认金币 (Lucci); 所有金币同步统一取此值, 避免各处硬编码漂移。
    public const int DefaultLucci = 1234567;

    // 点券 (NX Cash) 的模拟器侧保守上限。
    // 客户端 op 201 (sub_5CFE29 -> sub_6E4AFE) 写 Cash 数组时没有上限校验
    // (只有 op 122 的 sub_6E4E23 会 min(value, sub_5062E9)), 这里仍沿用后者给出的
    // 3,000,000 作为封顶, 避免无限累加导致数值/显示异常。
    public const int MaxCash = 3_000_000;

    // 客户端默认金币上限（sub_5062E9: 3,000,000 × 倍率，倍率为 0 时按 1 计）。
    public const int MaxLucci = 3_000_000;

    public const int DefaultLevel = 5;

    public const string DefaultMotto = "PopTag Forever!";
    public const string DefaultFavorite = "Bazzi";

    // charName 传 null 时取 username（对应原版构造参数默认值 charName = username）；
    // inventory 传 null 时取 StarterKit.DefaultInventory()（对应原版默认值）。
    // 其余默认值与原版逐项一致：level=5、exp=0、lucci=1234567、cash/win/draw/lose=0、
    // motto="PopTag Forever!"、favorite="Bazzi"、bomber=Dao(0)。
    public PlayerProfile(
        int userId,
        string username,
        string? charName = null,
        int level = DefaultLevel,
        int exp = 0,
        int lucci = DefaultLucci,
        int cash = 0,
        int win = 0,
        int draw = 0,
        int lose = 0,
        string motto = DefaultMotto,
        string favorite = DefaultFavorite,
        int bomber = (int)CharacterType.Dao,
        int gender = 0,
        bool profilePublic = true,
        string birthday = "",
        string coupleNotice = "",
        string coupleMessage = "",
        IEnumerable<UserItemEntry>? inventory = null)
    {
        UserId = userId;
        Username = username ?? throw new ArgumentNullException(nameof(username));
        CharName = charName ?? username;
        Level = level;
        Exp = exp;
        Lucci = lucci;
        Cash = cash;
        Win = win;
        Draw = draw;
        Lose = lose;
        Motto = motto ?? throw new ArgumentNullException(nameof(motto));
        Favorite = favorite ?? throw new ArgumentNullException(nameof(favorite));
        Bomber = bomber;
        Gender = gender;
        ProfilePublic = profilePublic;
        Birthday = birthday ?? "";
        CoupleNotice = coupleNotice ?? "";
        CoupleMessage = coupleMessage ?? "";
        MutableInventory = inventory is null
            ? new List<UserItemEntry>(StarterKit.DefaultInventory())
            : new List<UserItemEntry>(inventory);
    }

    public int UserId { get; }
    public string Username { get; }
    public string CharName { get; set; }
    public int Level { get; set; }
    public int Exp { get; set; }
    public int Lucci { get; set; }
    public int Cash { get; set; }
    public int Win { get; set; }
    public int Draw { get; set; }
    public int Lose { get; set; }
    public string Motto { get; set; }
    public string Favorite { get; set; }

    // 玩家当前选中的角色
    public int Bomber { get; set; }

    // MyPage 个人资料（op65/op291 提交、op73 名片回填）：
    // 性别 0=男 1=女；个人信息公开开关（关时他人名片介绍/生日/性别显示 Private）；
    // 生日、情侣/单身宣言 A（op65 s5）、情侣共同留言 B（op291）。
    public int Gender { get; set; }
    public bool ProfilePublic { get; set; }
    public string Birthday { get; set; }
    public string CoupleNotice { get; set; }
    public string CoupleMessage { get; set; }

    // 库存的内部可变列表（原版 internal mutableInventory）。
    // 仅供同程序集的 PlayerService / GmService 做变更；其余调用方只读 Inventory。
    internal List<UserItemEntry> MutableInventory { get; }

    // 玩家统一库存（背包 + 已穿戴装备的单一事实源）。
    // EquipSlot == null 表示在背包中；非空表示已穿戴在对应复合槽位。
    // 只读视图（与内部列表共享同一份数据，变更立即可见），所有变更须经 PlayerService。
    public IReadOnlyList<UserItemEntry> Inventory => MutableInventory;

    // 背包未穿戴物品视图（兼容旧调用点；底层与 Inventory 共享单一事实源，每次访问重新过滤）。
    public IReadOnlyList<UserItemEntry> Items =>
        MutableInventory.Where(entry => !entry.IsEquipped).ToList();

    // 已穿戴的复合槽位 → itemId 映射视图（兼容旧调用点；底层与 Inventory 共享单一事实源，
    // 每次访问重新构建；同一槽位多条时后条覆盖前条，与原版 buildMap 一致）。
    public IReadOnlyDictionary<int, int> Equips
    {
        get
        {
            var map = new Dictionary<int, int>();
            foreach (var entry in MutableInventory)
            {
                var slot = entry.EquipSlot;
                if (slot is not null && slot.Value != EquipSlot.Bag && entry.ItemId != 0)
                {
                    map[slot.Value] = entry.ItemId;
                }
            }

            return map;
        }
    }

    public bool HasItem(int itemId) => MutableInventory.Any(entry => entry.ItemId == itemId);

    public bool HasEquippedItem(int itemId) =>
        MutableInventory.Any(entry => entry.ItemId == itemId && entry.IsEquipped);
}
