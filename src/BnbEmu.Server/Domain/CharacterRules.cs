using System;

namespace BnbEmu.Server.Domain;

// 角色映射与进阶规则（单一事实源）。
//
// 统一收口原分散在 CreateSessionReq / Room / SelectBomberReq / UserInfoReq
// 与 packet/user/UserInventory 的角色规则。
public static class CharacterRules
{
    public const int MaridEvoCardItemId = 2082;

    // 基础角色上报值（蓝蓝 Marid）与进阶形态（蓝妹妹 LuxuryMarid）的 bomber id。
    private const int MaridBomberId = (int)CharacterType.Marid;
    private const int LuxuryMaridBomberId = (int)CharacterType.PoshEvie;

    // 超级/隐藏角色区间与客户端本地槽位能表达的区间（见 ResolveRoomEntryBomber）。
    private const int SuperBomberMin = 16;
    private const int SuperBomberMax = DomainConstants.MaxBomberId;
    private const int LocalSlotBomberMin = 0;
    private const int LocalSlotBomberMax = 15;

    // 随机选角：基础 8 角色 + 隐藏角色 30/31 各 2%（百分制抽签）。
    private const int RandomRollPercent = 100;
    private const int RandomBasePoolSize = 8;
    private const int RandomLodumaniPercentEnd = 2;   // [0,2) → Lodumani
    private const int RandomSantaPercentEnd = 4;      // [2,4) → Santa

    // 解析选角实际生效的角色 ID：
    // 客户端在选角界面点击进阶角色时会上报基础角色 4（蓝蓝 Marid），
    // 当玩家持有并装备 2082 进阶卡（或未传入档案的规则查询）时映射为进阶形态 10（蓝妹妹 LuxuryMarid）。
    public static int ResolveEffectiveBomber(int requestedBomber, PlayerProfile? profile = null) =>
        requestedBomber == MaridBomberId &&
        (profile is null || profile.HasEquippedItem(MaridEvoCardItemId))
            ? LuxuryMaridBomberId
            : requestedBomber;

    // 建房/加入房间时解析真人角色。
    //
    // 建房包（op 75）/加入包里的 bombers 是客户端本地槽位值，表达不了
    // 16..31 的超级/隐藏角色：真机日志里档案已保存 31（超级宝宝）时，
    // 每次建房仍上报 bombers=[5]。旧逻辑把 0..15 的上报值当权威并写回
    // 档案，于是超级角色被洗成 5，下次建房角色就变了（2026-12-13）。
    // 真正的换角走 op 87/op 73 并已先行落库，所以这里档案为 16..31 且
    // 上报为 0..15 时保留档案值；上报本身是 16..31 时按上报生效。
    public static int ResolveRoomEntryBomber(int? requestedBomber, PlayerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Bomber is >= SuperBomberMin and <= SuperBomberMax &&
            (requestedBomber is null ||
             requestedBomber.Value is >= LocalSlotBomberMin and <= LocalSlotBomberMax))
        {
            return profile.Bomber;
        }

        if (requestedBomber is not null &&
            requestedBomber.Value is >= LocalSlotBomberMin and <= SuperBomberMax)
        {
            return ResolveEffectiveBomber(requestedBomber.Value, profile);
        }

        return ResolveEffectiveBomber(profile.Bomber, profile);
    }

    // 随机选角（协议哨兵 id 13）真随机：基础 8 角色均分，
    // 隐藏角色 30/31 各 2%（合计 4%），与官方「选随机小概率抽中隐藏」一致。
    // 此前 StartGameReq 把 13 写死成 Lucy，永远抽不到隐藏角色。
    // rng 传 null 时用 Random.Shared（线程安全，对应原版 Random.Default）；
    // 传入的 Random 实例本身非线程安全，调用方负责串行使用（业务线程模型下成立）。
    public static int RollRandomBomber(Random? rng = null)
    {
        rng ??= Random.Shared;
        return rng.Next(RandomRollPercent) switch
        {
            < RandomLodumaniPercentEnd => (int)CharacterType.Lodumani,
            < RandomSantaPercentEnd => (int)CharacterType.Santa,
            _ => rng.Next(RandomBasePoolSize),
        };
    }

    // 角色 (bomber id) → 模型名（供 op 60 cat=3 表情/动作定义同步用）。
    // 0..31 全覆盖（名字取 BomberAttr/资源码对照，见
    // ~/workspace/rea/hidden-characters-findings.md）；30/31 顺序待真机定。
    public static string BomberModelName(int bomber) => bomber switch
    {
        1 => "Diz",
        2 => "Moss",
        3 => "Melvin",
        4 or 10 => "Marid",
        5 => "Boz",
        6 => "Ike",
        7 => "Plunk",
        8 => "Daltokki",
        9 => "Su",
        11 => "LuxuryKephi",
        12 or 13 => "SuperUni",
        14 => "SuperDao",
        15 => "SuperDaltokki",
        16 => "Erini",
        17 => "SuperMoss",
        18 => "SuperDiz",
        19 => "Ray",
        20 => "GstaZombie",
        21 => "Thrilla",
        22 => "ZombieSue",
        23 => "MrGhooost",
        24 => "Npc05",
        25 => "SuperSu",
        26 => "Lucy",
        27 => "SuperRay",
        28 => "SuperLucy",
        29 => "SuperErini",
        30 => "Lodumani",
        31 => "Santa",
        _ => "Dao",
    };
}
