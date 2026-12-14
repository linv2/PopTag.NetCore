using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// op 139 水泡标志与形状常量。
public static class BombFlag
{
    // bit5：发射型水泡（带落点飞行），置位时包内多 3B 落点/方向，不补客户端全字段错位。
    public const int Launched = 0x20;

    // 怪物/非玩家泡槽位编号（与 MonsterPacketConstants.MonsterBombSlot 同值）。
    public const int MonsterBombSlot = MonsterPacketConstants.MonsterBombSlot;

    // 常规十字/实心方块。
    public const int ShapeNormal = 0;

    // 单向定向水柱（后跟 E1 方向）。
    public const int ShapeBeam = 1;

    // 空心矩形水波（后跟 E1 距离）。
    public const int ShapeHollowRect = 2;
}

// S→C op 139：放置水泡确认广播（处理 0x0054A3EA）。客户端每发 C→S op 106 须严格一问一答回显，
// 收到才完成待确认泡的 BombToken 匹配与 BombId 赋值。
// 定长：E2(ContextSlot 校验不符整包丢弃) + E1(SlotId) + E4(BombToken 原样回显)
// + E4(SourceX) + E4(SourceY)（炮台起飞点，玩家/怪物为 0）+ E1(OriginGridX) + E1(OriginGridY)
// + E1(IsSquareExplosion 非 0 实心方块爆炸，优先于 Shape) + E1(BombFlags 低 4 位威力/0x20 飞行/
// 0x40 怪物贴图/0x80 特殊)；飞行时插入 E1(LandingGridX)+E1(LandingGridY)+E1(LaunchDirection)；
// 再 E2(BombId) + E2(InitialState 读出不参与建泡) + E1(Shape)，Shape 1/2 时尾跟 E1(ShapeParam)。
public sealed record SetBomberEventPacket(
    int SlotId,
    int OriginGridX,
    int OriginGridY,
    int? BombToken = null,
    int? BombId = null,
    int ContextSlot = 0,
    int IsSquareExplosion = 0,
    int BombFlags = 1,
    int? LandingGridX = null,
    int? LandingGridY = null,
    int LaunchDirection = 0,
    int SourceX = 0,
    int SourceY = 0,
    int InitialState = 0,
    int Shape = BombFlag.ShapeNormal,
    int ShapeParam = 0) : OutboundPacket
{
    public int? BombToken { get; init; } = BombToken ?? SlotId;
    public int? BombId { get; init; } = BombId ?? BombToken ?? SlotId;
    public int? LandingGridX { get; init; } = LandingGridX ?? OriginGridX;
    public int? LandingGridY { get; init; } = LandingGridY ?? OriginGridY;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(ContextSlot);
        writer.WriteByte(SlotId);
        writer.WriteInt32(BombToken!.Value);
        writer.WriteInt32(SourceX);
        writer.WriteInt32(SourceY);
        writer.WriteByte(OriginGridX);
        writer.WriteByte(OriginGridY);
        writer.WriteByte(IsSquareExplosion);
        writer.WriteByte(BombFlags);
        if ((BombFlags & BombFlag.Launched) != 0)
        {
            writer.WriteByte(LandingGridX!.Value);
            writer.WriteByte(LandingGridY!.Value);
            writer.WriteByte(LaunchDirection);
        }

        writer.WriteUInt16(BombId!.Value);
        writer.WriteUInt16(InitialState);
        writer.WriteByte(Shape);
        if (Shape is BombFlag.ShapeBeam or BombFlag.ShapeHollowRect)
        {
            writer.WriteByte(ShapeParam);
        }
    }
}
