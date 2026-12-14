using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// op 146 bomber 事件状态码（处理器 0x54DDD1 跳转表）：
// 1 受击下马、2 困住、3 被救脱困、4 死亡掉装备、5 死亡名单、6 复活、
// 8 弹簧跳、9 开护盾、10 收护盾、12 脱困不改坐标、13 复活卡特效。
// 护盾剩余帧数由客户端本地维护，服务端只决定何时开/收；无盾时发 10 会白响收盾音须拦截。
public static class BomberState
{
    public const int Dismount = 1;
    public const int Trapped = 2;
    public const int Saved = 3;
    public const int DeathDrop = 4;
    public const int DeathList = 5;
    public const int Revive = 6;
    public const int Spring = 8;
    public const int Shield = 9;
    public const int ShieldEnd = 10;
    public const int Free = 12;
    public const int ReviveCard = 13;

    // 死亡名单坐标哨兵（客户端表示无坐标可设）。
    public const int DeathCoord = 9999;
}

// S→C op 146：局内 bomber 事件伞。通用头 E1((State<<4)|SlotId) + E2(X) + E2(Y)，
// State 3 且 SaverSlot>=0 时尾跟 E1(SaverSlot)。
// State 2/3/4/8 的 X/Y 必须是目标当前像素坐标，传 0 会把角色瞬移到左上角。
public sealed record SetBomberStatePacket(
    int SlotId, int State, int X = 0, int Y = 0, int SaverSlot = -1) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(((State & 0x0F) << 4) | (SlotId & 0x0F));
        writer.WriteUInt16(X);
        writer.WriteUInt16(Y);
        if (SaverSlot >= 0)
        {
            writer.WriteByte(SaverSlot & 0x0F);
        }
    }
}

// S→C op 146 State=8 弹簧鞋跳跃变体：头 + E2(X)+E2(Y) + E1(DstRow)+E1(DstCol)+E1((JumpCount<<4)|Dir)。
public sealed record BomberSpringJumpPacket(
    int SlotId, int X, int Y, int DstRow, int DstCol, int JumpCount, int Dir) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(((BomberState.Spring & 0x0F) << 4) | (SlotId & 0x0F));
        writer.WriteUInt16(X);
        writer.WriteUInt16(Y);
        writer.WriteByte(DstRow & 0xFF);
        writer.WriteByte(DstCol & 0xFF);
        writer.WriteByte(((JumpCount & 0x0F) << 4) | (Dir & 0x0F));
    }
}

// S→C op 146 State=5 死亡名单变体（真正「有人死了」的广播；单字节 op 159 只置状态）。
// 通用头槽号不能写死 0：客户端先按头槽取 bomber，取不到整包跳过；
// 默认取名单第一槽（判空发生在摘除之前，名单内 bomber 必定还在）。
public sealed record BomberDeathListPacket(
    IReadOnlyList<int> Slots,
    int X = BomberState.DeathCoord,
    int Y = BomberState.DeathCoord,
    int? HeaderSlot = null) : OutboundPacket
{
    public IReadOnlyList<int> Slots { get; init; } = Slots.ToArray();
    public int? HeaderSlot { get; init; } = HeaderSlot ?? (Slots.Count > 0 ? Slots[0] : 0);

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(((BomberState.DeathList & 0x0F) << 4) | (HeaderSlot!.Value & 0x0F));
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);
        writer.WriteByte(Slots.Count & 0x0F);
        foreach (var slot in Slots)
        {
            writer.WriteByte(slot & 0x0F);
            writer.WriteUInt16(X);
            writer.WriteUInt16(Y);
        }
    }
}

// S→C op 146 State=4 死亡爆装备变体：头 + E2(X)+E2(Y) + E1(KillerSlot) + E1(count)
// + count×(E1 Row + E1 Col + E2 ItemSeq)，drops 截断 255 件。
public sealed record BomberDeathDropPacket(
    int SlotId,
    int X,
    int Y,
    IReadOnlyList<ItemDropEntry> Drops,
    int KillerSlot = -1) : OutboundPacket
{
    public IReadOnlyList<ItemDropEntry> Drops { get; init; } = Drops.Take(255).ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(((BomberState.DeathDrop & 0x0F) << 4) | (SlotId & 0x0F));
        writer.WriteUInt16(X);
        writer.WriteUInt16(Y);
        writer.WriteByte(KillerSlot & 0xFF);
        writer.WriteByte(Drops.Count & 0xFF);
        foreach (var drop in Drops)
        {
            writer.WriteByte(drop.Row & 0xFF);
            writer.WriteByte(drop.Col & 0xFF);
            writer.WriteUInt16(drop.ItemSeq & 0xFFFF);
        }
    }
}
