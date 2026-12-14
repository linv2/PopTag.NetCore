using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 怪物模式（mode 14）网络对象与阶段事件包组。
public static class MonsterPacketConstants
{
    // CStageClearComponent 固定组件 ID（op 151 头字段）。
    public const int StageClearComponentId = 14;

    // 怪物泡槽号（SetBomberEvent 中定义，激光包首字节同值）。
    public const int MonsterBombSlot = 9;
}

// S→C op 178：授予指定网络对象本地控制权；不存在的 ObjectId 客户端安全忽略。
public sealed record MonsterControlPacket(int ObjectId, int OwnerSlot) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(OwnerSlot);
    }
}

// S→C op 179：销毁并移除网络对象。
public sealed record MonsterDespawnPacket(int ObjectId, int Param) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(ObjectId);
        writer.WriteInt32(Param);
    }
}

// S→C op 177：动态创建网络怪物/投射物（Type=9 为 CGOSealBomb），
// EncodedInit 为原样带回的 24B 混淆初始化块（模板字节，长度强校验）。
public sealed record MonsterCreatePacket(
    int ObjectId, int OwnerSlot, int Type, byte[] EncodedInit) : OutboundPacket
{
    public byte[] EncodedInit { get; init; } =
        PacketEncoding.RequireLength(EncodedInit, 24, nameof(EncodedInit));

    public override string ToString() =>
        $"MonsterCreatePacket {{ ObjectId = {ObjectId}, OwnerSlot = {OwnerSlot}, Type = {Type}, EncodedInit = <24B> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(OwnerSlot);
        writer.WriteUInt16(Type);
        writer.WriteRawBytes(EncodedInit);
    }
}

// S→C op 151：怪物阶段通用事件 E2(14) + E2(ObjectId) + E1(Event) + 载荷。
// EncodedPayload 非空时原样透传原始编码字节；为空且 Event=1 时写 E4(X)+E4(Y) 坐标；
// Boss 锁泡的无载荷 Event=1 请用 MonsterBossLockedPacket。
public sealed record MonsterStageEventPacket(
    int ObjectId,
    int Event,
    int X = 0,
    int Y = 0,
    byte[]? EncodedPayload = null) : OutboundPacket
{
    public byte[]? EncodedPayload { get; init; } = EncodedPayload?.ToArray();

    public override string ToString() =>
        $"MonsterStageEventPacket {{ ObjectId = {ObjectId}, Event = {Event}, X = {X}, Y = {Y}, " +
        $"EncodedPayload = <{EncodedPayload?.Length.ToString() ?? "null"}> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(MonsterPacketConstants.StageClearComponentId);
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(Event);
        if (EncodedPayload is not null)
        {
            writer.WriteRawBytes(EncodedPayload);
        }
        else if (Event == 1)
        {
            writer.WriteInt32(X);
            writer.WriteInt32(Y);
        }
    }
}

// S→C op 151 Event=2：怪物血量同步。
public sealed record MonsterHealthPacket(int ObjectId, int Hp) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(MonsterPacketConstants.StageClearComponentId);
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(2);
        writer.WriteUInt16(Hp);
    }
}

// S→C op 151 Event=1 无载荷变体：Boss 血量归 0 进入锁泡困住态。
public sealed record MonsterBossLockedPacket(int ObjectId) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(MonsterPacketConstants.StageClearComponentId);
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(1);
    }
}

// S→C op 151 Event=6：怪物速度设置。
public sealed record MonsterSpeedPacket(int ObjectId, int Speed) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(MonsterPacketConstants.StageClearComponentId);
        writer.WriteUInt16(ObjectId);
        writer.WriteByte(6);
        writer.WriteByte(Speed);
    }
}

// S→C op 183：怪物掉落道具通知，坐标序 (Row, Col)。
public sealed record MonsterDropItemPacket(int ItemSeq, int ItemType, int Row, int Col) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(ItemSeq);
        writer.WriteByte(ItemType);
        writer.WriteByte(Row);
        writer.WriteByte(Col);
    }
}

// S→C op 268：机器人 Boss 原生激光特效，客户端自理碰撞与生命周期。
public sealed record MonsterLaserPacket(
    int Row, int Col, int Kind, int Direction, int Color, int Width, int Length, int DurationMs) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(MonsterPacketConstants.MonsterBombSlot);
        writer.WriteByte(Row);
        writer.WriteByte(Col);
        writer.WriteByte(Kind);
        writer.WriteByte(Direction);
        writer.WriteByte(Color);
        writer.WriteByte(Width);
        writer.WriteByte(Length);
        writer.WriteInt32(DurationMs);
    }
}
