using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 开局单槽位只读配置快照：op 112 名册的唯一数据来源（谁参战、出生点、角色、队伍）。
public sealed record GameStartSlotConfig(int SlotIdx, int SpawnPos, int Bomber, int Team);

// 出生点分配：op 112 的 SpawnPos 是「这局谁站在哪」的唯一来源，不能沿用抓包固定排列。
public static class SpawnPositions
{
    // 客户端选「问号」随机角色的 id。
    public const int RandomCharacterId = 13;

    // 产生本局出生点分配表（按真实槽号索引）：先洗 0..spawnCount 排列，
    // 再按参战槽号升序依次取用；未参战槽保持自身槽号，超额槽退回自身槽号。
    // 出生点数由地图决定（min(maxPlayer,8)），4 人图只有 0..3。
    // rng 可注入以便回归测试固定种子（原版全局可变 spawnRandom 收敛为参数）。
    public static int[] Assign(int mapId, IReadOnlyList<int> activeSlots, Random? rng = null)
    {
        var order = MapCatalog.SpawnPermutation(mapId, rng);
        var result = Enumerable.Range(0, DomainConstants.MaxSessionSlots).ToArray();
        var sorted = activeSlots
            .Where(slot => slot is >= 0 and < DomainConstants.MaxSessionSlots)
            .OrderBy(slot => slot)
            .ToArray();
        for (var i = 0; i < sorted.Length && i < order.Length; i++)
        {
            result[sorted[i]] = order[i];
        }

        return result;
    }
}

// S→C op 112：对局地图与槽位出生点/角色初始化（CPrepareStage case 112，0x0051F29C）。
// 包体：E4(RandomSeed) + E2(ThemeId) + EncodeCipherStr(MapName) + E4(MapId)
// + E1(GameOptions) + E1(Flag) + E1(slotCount) + 每槽 17B
// (E1 SlotIdx 真实槽号 + E1 SpawnPos + E1 Bomber + E1 Team 0 玩家/8 AI + E1(0) + E4×3 保留)
// + E1(ObsCount) + E1(Field1) + E1(Field2) + E1(TimeLimitSec)。
// 名册只发真参战槽、槽号不重排，超 8 条截断（客户端只有 8 组槽位数组）。
// 默认值保留抓包原值（Cemetery04 等）供逐字节比对。
public sealed record GameStartMapInfoPacket(
    IReadOnlyList<GameStartSlotConfig> SlotConfigs,
    int RandomSeed = 0x7E022E6B,
    int ThemeId = 29,
    string MapName = "Cemetery04",
    int MapId = 176,
    int GameOptions = 15,
    int Flag = 0,
    int ObsCount = 0,
    int Field1 = 0,
    int Field2 = 0,
    int TimeLimitSec = 0) : OutboundPacket
{
    public IReadOnlyList<GameStartSlotConfig> SlotConfigs { get; init; } = SlotConfigs.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(RandomSeed);
        writer.WriteUInt16(ThemeId);
        writer.WriteCipherString(MapName);
        writer.WriteInt32(MapId);
        writer.WriteByte(GameOptions);
        writer.WriteByte(Flag);

        var roster = SlotConfigs.Take(DomainConstants.MaxSessionSlots).ToArray();
        writer.WriteByte(roster.Length);
        foreach (var cfg in roster)
        {
            writer.WriteByte(cfg.SlotIdx);
            writer.WriteByte(cfg.SpawnPos);
            writer.WriteByte(cfg.Bomber);
            writer.WriteByte(cfg.Team);
            writer.WriteByte(0);
            writer.WriteInt32(0);
            writer.WriteInt32(0);
            writer.WriteInt32(0);
        }

        writer.WriteByte(ObsCount);
        writer.WriteByte(Field1);
        writer.WriteByte(Field2);
        writer.WriteByte(TimeLimitSec);
    }
}
