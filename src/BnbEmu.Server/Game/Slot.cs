// 移植自 BnbEmu main/kotlin/bnbemu/server/Slot.kt（基线 e5f5491），逐函数对照。
using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

/// <summary>
/// 房间槽位的唯一占用者模型（代数数据类型，编译期杜绝“既是真人又是 AI”等非法组合态）。
/// </summary>
public abstract record SlotOccupant
{
    private SlotOccupant()
    {
    }

    /// <summary>空槽（开放还是封闭由 <see cref="Slot.State"/> 的 Closed 位 决定）。</summary>
    public sealed record Empty : SlotOccupant;

    /// <summary>远端真人玩家：绑定持久化账号 ID 与可选 TCP 连接。</summary>
    public sealed record Human(int UserId, ClientSession? Client = null) : SlotOccupant;

    /// <summary>服务端 PvP 机器人：协议上等价于普通玩家（op 100 / op 150 Human 槽），由服务端驱动，不落盘。</summary>
    public sealed record ServerBot(PlayerProfile Profile, string BrainId = BotBrainRegistry.DefaultBrainId) : SlotOccupant;

    /// <summary>客户端本地 AI（练习房 / 激战模式，由客户端 CAIPlayer 驱动，走 op 103）。</summary>
    public sealed record ClientAi(int Level = Packets.Room.SlotFlag.DefaultAiLevel) : SlotOccupant;
}

/// <summary>单个房间槽位：占用者 + 3 字节协议元数据（[0]状态 [1]角色 [2]颜色）。</summary>
public sealed class Slot
{
    public Slot(SlotOccupant? occupant = null, byte[]? meta = null)
    {
        Occupant = occupant ?? new SlotOccupant.Empty();
        Meta = meta ?? new byte[3];
    }

    /// <summary>当前占用者（唯一事实源；业务在游戏线程串行读写）。</summary>
    public SlotOccupant Occupant { get; set; }

    /// <summary>3 字节槽位元数据：[0]状态、[1]角色、[2]颜色。</summary>
    public byte[] Meta { get; }

    /// <summary>练习/激战模式关闭客户端 AI 槽位后再重开时沿用的难度档记忆值（不影响占用者状态真相）。</summary>
    public int RememberedAiLevel { get; private set; } = Packets.Room.SlotFlag.DefaultAiLevel;

    /// <summary>槽位状态字节（meta[0]，无符号读出）。</summary>
    public int State
    {
        get => Meta[0];
        set => Meta[0] = (byte)value;
    }

    /// <summary>槽位角色字节（meta[1]，无符号读出）。</summary>
    public int Bomber
    {
        get => Meta[1];
        set => Meta[1] = (byte)value;
    }

    /// <summary>槽位颜色字节（meta[2]，无符号读出）。</summary>
    public int Color
    {
        get => Meta[2];
        set => Meta[2] = (byte)value;
    }

    /// <summary>导出包层 3B meta 快照（SetPlayer/SetPlayerReadyResult/SetSlotState 的入参形状）。</summary>
    public Packets.Room.SlotMeta ToSnapshot() => new(State, Bomber, Color);

    /// <summary>槽位是否有任何参战者入座（真人 / 服务端 Bot / 客户端本地 AI）。</summary>
    public bool IsOccupied => Occupant is not SlotOccupant.Empty;

    /// <summary>
    /// 协议层是否按“普通玩家”呈现给客户端（发 op 100 SetPlayer / op 150 slotType=1，不发 op 103）。
    /// 包括远端真人和服务端 PvP Bot。
    /// </summary>
    public bool IsProtocolHuman => Occupant is SlotOccupant.Human or SlotOccupant.ServerBot;

    public SlotOccupant.Human? HumanOccupant => Occupant as SlotOccupant.Human;

    public SlotOccupant.ServerBot? BotOccupant => Occupant as SlotOccupant.ServerBot;

    public SlotOccupant.ClientAi? ClientAiOccupant => Occupant as SlotOccupant.ClientAi;

    public ClientSession? HumanClient => HumanOccupant?.Client;

    public int? HumanUserId => HumanOccupant?.UserId;

    public void AssignHuman(int userId, ClientSession? client = null) =>
        Occupant = new SlotOccupant.Human(userId, client);

    public void AssignServerBot(PlayerProfile profile, string brainId = BotBrainRegistry.DefaultBrainId) =>
        Occupant = new SlotOccupant.ServerBot(profile, brainId);

    public void AssignClientAi(int? level = null)
    {
        var clamped = Math.Clamp(level ?? RememberedAiLevel, 0, 4);
        RememberedAiLevel = clamped;
        Occupant = new SlotOccupant.ClientAi(clamped);
    }

    public void Clear() => Occupant = new SlotOccupant.Empty();

    /// <summary>把 3 字节 meta 原样写入出站包（原 Slot.Encode → EncodeBuffer(meta)，不做 SSD 变换）。</summary>
    public void WriteMeta(ref PacketWriter writer) => writer.WriteRawBytes(Meta);

    /// <summary>
    /// 按客户端 sub_78E290 → sub_75DAF0 规则编码 3 字节房间槽位元数据并写入出站包：
    /// state 原样、bomber 取低 6 位、color 取低 5 位，整体经 SSD 变换（原 EncodeSlotMeta）。
    /// </summary>
    public static void WriteEncodedMeta(ref PacketWriter writer, int state = 0, int bomber = 0, int color = 0)
    {
        Span<byte> plain = stackalloc byte[3]
        {
            (byte)(state & 0xFF),
            (byte)(bomber & Packets.Room.SlotFlag.BomberMask),
            (byte)(color & Packets.Room.SlotFlag.ColorMask),
        };
        writer.WriteRawBytes(SsdCodec.Encode(plain));
    }

    /// <summary>以槽位当前 meta 编码写入（原 EncodeSlotMeta(slot)）。</summary>
    public static void WriteEncodedMeta(ref PacketWriter writer, Slot slot) =>
        WriteEncodedMeta(ref writer, slot.State, slot.Bomber, slot.Color);
}

/// <summary>槽位档案解析（原 service/PlayerService.kt 的 Slot.protocolProfile / humanProfile 扩展）。</summary>
public static class SlotProfileExtensions
{
    /// <summary>解析槽位对应的协议玩家档案（远端真人查仓储，服务端 Bot 返回内存虚拟档案，空槽/客户端 AI 为 null）。</summary>
    public static PlayerProfile? ProtocolProfile(this Slot slot, GameContext game) => slot.Occupant switch
    {
        SlotOccupant.Human human => game.Players.FindByUserId(human.UserId),
        SlotOccupant.ServerBot bot => bot.Profile,
        _ => null,
    };

    /// <summary>仅当槽位为真实人类玩家时返回持久化档案（用于写回战绩/存档，绝不把 Bot 落盘）。</summary>
    public static PlayerProfile? HumanProfile(this Slot slot, GameContext game) =>
        slot.HumanOccupant is { } human ? game.Players.FindByUserId(human.UserId) : null;
}
