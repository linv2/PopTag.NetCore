using Microsoft.Extensions.Logging;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// 怪物模式（mode 14）C→S handler 群：字段解码在此，业务全在 MonsterBattleController。
// 宽容语义与原版一致：定长包长度不符静默丢弃（IsWellFormed=false），不回包、不抛异常。
internal static class MonsterHandlerSupport
{
    // 当前会话所在房间的怪物控制器；会话不在房内真人名单里时返回 null（防伪造包）。
    public static MonsterBattleController? ActiveMonsterController(ClientSession session)
    {
        var room = BattleHandlerSupport.RoomOf(session);
        if (room is null || !room.UniqueClients.Contains(session))
        {
            return null;
        }

        return room.Battle?.Monster;
    }
}

// C→S op 114 (`sub_586166`)：怪物受到伤害（普通/Boss 扣血、冰怪碰破、脚本自伤 playerSlot=65535）。
// 载荷：E2(objId) E2(damage) E2(playerSlot)（6B）。
public sealed record MonsterDamageRequest(
    bool IsWellFormed, int ObjectId, int Damage, int PlayerSlot)
    : IInboundPacket<MonsterDamageRequest>
{
    public static MonsterDamageRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 6)
        {
            return new MonsterDamageRequest(false, 0, 0, 0);
        }

        return new MonsterDamageRequest(
            true, reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
    }
}

public sealed class MonsterDamageHandler(GameContext game) : IPacketHandler<MonsterDamageRequest>
{
    public void Handle(ClientSession session, MonsterDamageRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnDamage(
                request.ObjectId, request.Damage, request.PlayerSlot);
        }
    }
}

// C→S op 115 (`sub_58492F`)：Boss 血量归 0 进锁泡 (state=32) 后玩家触碰终结。
// 载荷：E2(objId) E2(playerSlot)（4B）。
public sealed record MonsterFinishRequest(bool IsWellFormed, int ObjectId, int ReportedSlot)
    : IInboundPacket<MonsterFinishRequest>
{
    public static MonsterFinishRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 4)
        {
            return new MonsterFinishRequest(false, 0, 0);
        }

        return new MonsterFinishRequest(true, reader.ReadUInt16(), reader.ReadUInt16());
    }
}

public sealed class MonsterFinishHandler(GameContext game) : IPacketHandler<MonsterFinishRequest>
{
    public void Handle(ClientSession session, MonsterFinishRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            return;
        }

        var monster = MonsterHandlerSupport.ActiveMonsterController(session);
        if (monster is null)
        {
            return;
        }

        var senderSlot = monster.ResolveHumanSlot(session, request.ReportedSlot);
        if (senderSlot is { } slot)
        {
            monster.OnFinish(request.ObjectId, slot);
        }
    }
}

// C→S op 116 (`sub_58F12C` 等 26 处)：怪物状态同步与脚本事件上报。
// 载荷：E2(objId) E2(event) + [payload]（payload 原样透传给控制器）。
public sealed record MonsterStateRequest(
    bool IsWellFormed, int ObjectId, int Event, byte[] Payload)
    : IInboundPacket<MonsterStateRequest>
{
    public static MonsterStateRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < 4)
        {
            return new MonsterStateRequest(false, 0, 0, []);
        }

        var objectId = reader.ReadUInt16();
        var eventId = reader.ReadUInt16();
        var payload = reader.ReadRawBytes(reader.Remaining);
        return new MonsterStateRequest(true, objectId, eventId, payload);
    }
}

public sealed class MonsterStateHandler(GameContext game) : IPacketHandler<MonsterStateRequest>
{
    public void Handle(ClientSession session, MonsterStateRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnStateEvent(
                request.ObjectId, request.Event, request.Payload);
        }
    }
}

// C→S op 117：怪物 5 种攻击请求。
// 载荷：E2(objId) E1(kind) + [payload]：
// - kind 1 (directionDest 定向水柱): E1(power) E1(dir) E1(row) E1(col) (4B)
// - kind 2 (rectangle 空心矩形):     E1(distance) E1(row) E1(col) (3B)
// - kind 3 (autokick 飞行水泡):      E1(power|0x20) E1(dstRow) E1(dstCol) E1(dir)
//                                    E2(durationMs) E1(srcRow) E1(srcCol) (8B)
// - kind 4 (CGOSealBomb 坠地):       E1(power) E1(row) E1(col) (3B)
// - kind 6 (bombMissile 碰撞自爆):   E1(power) E1(row) E1(col) (3B)
// 总长只认 6/7/11B；kind 与尾长不匹配时静默丢弃（IsWellFormed=false）。
public sealed record MonsterAttackRequest(
    bool IsWellFormed,
    int ObjectId,
    int Kind,
    int Power,
    int Direction,
    int Row,
    int Col,
    int Distance,
    int DstRow,
    int DstCol,
    int DurationMs,
    int SrcRow,
    int SrcCol) : IInboundPacket<MonsterAttackRequest>
{
    public static MonsterAttackRequest Parse(ref PacketReader reader)
    {
        MonsterAttackRequest Invalid() =>
            new(false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        if (reader.Remaining is not (6 or 7 or 11))
        {
            return Invalid();
        }

        var objectId = reader.ReadUInt16();
        var kind = reader.ReadByte();
        var power = 0;
        var direction = 0;
        var row = 0;
        var col = 0;
        var distance = 0;
        var dstRow = 0;
        var dstCol = 0;
        var durationMs = 0;
        var srcRow = 0;
        var srcCol = 0;
        switch (kind)
        {
            case 1 when reader.Remaining == 4:
                power = reader.ReadByte();
                direction = reader.ReadByte();
                row = reader.ReadByte();
                col = reader.ReadByte();
                break;
            case 2 when reader.Remaining == 3:
                distance = reader.ReadByte();
                row = reader.ReadByte();
                col = reader.ReadByte();
                break;
            case 3 when reader.Remaining == 8:
                power = reader.ReadByte() & 0x1F;
                dstRow = reader.ReadByte();
                dstCol = reader.ReadByte();
                direction = reader.ReadByte();
                durationMs = reader.ReadUInt16();
                srcRow = reader.ReadByte();
                srcCol = reader.ReadByte();
                break;
            case 4 when reader.Remaining == 3:
            case 6 when reader.Remaining == 3:
                power = reader.ReadByte();
                row = reader.ReadByte();
                col = reader.ReadByte();
                break;
            default:
                return Invalid();
        }

        return new MonsterAttackRequest(
            true, objectId, kind, power, direction, row, col,
            distance, dstRow, dstCol, durationMs, srcRow, srcCol);
    }
}

public sealed class MonsterAttackHandler(GameContext game) : IPacketHandler<MonsterAttackRequest>
{
    public void Handle(ClientSession session, MonsterAttackRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            return;
        }

        var monster = MonsterHandlerSupport.ActiveMonsterController(session);
        if (monster is null)
        {
            return;
        }

        switch (request.Kind)
        {
            case 1:
                monster.OnAttackDirectional(
                    request.ObjectId, request.Power, request.Direction, request.Row, request.Col);
                break;
            case 2:
                monster.OnAttackRectangle(
                    request.ObjectId, request.Distance, request.Row, request.Col);
                break;
            case 3:
                monster.OnAttackProjectile(
                    request.ObjectId, request.Power, request.SrcRow, request.SrcCol,
                    request.DstRow, request.DstCol, request.DurationMs, request.Direction);
                break;
            case 4:
                monster.OnProjectileImpact(
                    request.ObjectId, request.Power, request.Row, request.Col);
                break;
            case 6:
                monster.OnMissileImpact(
                    request.ObjectId, request.Power, request.Row, request.Col);
                break;
        }
    }
}

// C→S op 127 (`sub_57B0EC`)：通关/阶段清理时按存活玩家槽位上报。
// 载荷：E1(slotId)（1B）。静默消费，防止未知 opcode 告警。
public sealed record StageClearAliveRequest(bool IsWellFormed, int SlotId)
    : IInboundPacket<StageClearAliveRequest>
{
    public static StageClearAliveRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 1)
        {
            return new StageClearAliveRequest(false, 0);
        }

        return new StageClearAliveRequest(true, reader.ReadByte());
    }
}

public sealed class StageClearAliveHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<StageClearAliveRequest>
{
    public void Handle(ClientSession session, StageClearAliveRequest request)
    {
        _ = session;
        if (request.IsWellFormed && game.Config.DebugMode)
        {
            logger?.LogDebug("[Monster] C127 StageClearAlive slot={SlotId}", request.SlotId);
        }
    }
}

// C→S op 131 (`sub_54CF5F`)：客户端收到 S169 mode=2 换盘并加载完成后的就绪回报。
// 载荷：E1(1)（1B）。
public sealed record MonsterBoardLoadedRequest(bool IsWellFormed, int Value)
    : IInboundPacket<MonsterBoardLoadedRequest>
{
    public static MonsterBoardLoadedRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 1)
        {
            return new MonsterBoardLoadedRequest(false, 0);
        }

        var value = reader.ReadByte();
        return new MonsterBoardLoadedRequest(value == 1, value);
    }
}

public sealed class MonsterBoardLoadedHandler(GameContext game)
    : IPacketHandler<MonsterBoardLoadedRequest>
{
    public void Handle(ClientSession session, MonsterBoardLoadedRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnBoardLoaded(session);
        }
    }
}

// C→S op 136 (`sub_64C5F4`)：动态刷怪或创建海豹落弹投射物 (type == 9)。
// 载荷：E2(type) + 24B(rawEncodedInit)（26B，初始化块原样透传）。
public sealed record MonsterCreateRequest(bool IsWellFormed, int Type, byte[] EncodedInit)
    : IInboundPacket<MonsterCreateRequest>
{
    public static MonsterCreateRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 26)
        {
            return new MonsterCreateRequest(false, 0, []);
        }

        var type = reader.ReadUInt16();
        var encodedInit = reader.ReadRawBytes(24);
        return new MonsterCreateRequest(true, type, encodedInit);
    }
}

public sealed class MonsterCreateHandler(GameContext game) : IPacketHandler<MonsterCreateRequest>
{
    public void Handle(ClientSession session, MonsterCreateRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            return;
        }

        var room = BattleHandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        var ownerSlot = BattleHandlerSupport.SlotIndexOf(room, session);
        if (ownerSlot < 0)
        {
            return;
        }

        room.Battle?.Monster?.OnCreate(request.Type, request.EncodedInit, ownerSlot);
    }
}

// C→S op 137 (`sub_64D5D5`)：本地控制器释放网络怪物/投射物。
// 载荷：E2(objId) E4(param)（6B）。
public sealed record MonsterDestroyRequest(bool IsWellFormed, int ObjectId, int Param)
    : IInboundPacket<MonsterDestroyRequest>
{
    public static MonsterDestroyRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 6)
        {
            return new MonsterDestroyRequest(false, 0, 0);
        }

        return new MonsterDestroyRequest(true, reader.ReadUInt16(), reader.ReadInt32());
    }
}

public sealed class MonsterDestroyHandler(GameContext game) : IPacketHandler<MonsterDestroyRequest>
{
    public void Handle(ClientSession session, MonsterDestroyRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnDestroy(
                request.ObjectId, request.Param);
        }
    }
}

// C→S op 141 (`sub_65DCA0`)：怪物掉落道具请求，必须回 S→C op 183 (`sub_5486A9`)。
// 载荷：E1(itemType) E1(row) E1(col)（3B，注意坐标序为先 row 后 col）。
public sealed record MonsterDropItemRequest(bool IsWellFormed, int ItemType, int Row, int Col)
    : IInboundPacket<MonsterDropItemRequest>
{
    public static MonsterDropItemRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 3)
        {
            return new MonsterDropItemRequest(false, 0, 0, 0);
        }

        return new MonsterDropItemRequest(
            true, reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
    }
}

public sealed class MonsterDropItemHandler(GameContext game)
    : IPacketHandler<MonsterDropItemRequest>
{
    public void Handle(ClientSession session, MonsterDropItemRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnDropItem(
                request.ItemType, request.Row, request.Col);
        }
    }
}

// C→S op 155 (`sub_58DCC7`)：机器人 Boss 发射激光请求 → 回 S→C op 268。
// 载荷：E2(objId) E1(row) E1(col) E1(9) E1(kind) E1(dir) E1(color) E1(width) E1(len)
//       E4(durationMs)（14B）。ownerMarker 恒为 9，不符静默丢弃。
public sealed record MonsterLaserRequest(
    bool IsWellFormed,
    int ObjectId,
    int Row,
    int Col,
    int OwnerMarker,
    int Kind,
    int Direction,
    int Color,
    int Width,
    int Length,
    int DurationMs) : IInboundPacket<MonsterLaserRequest>
{
    public static MonsterLaserRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 14)
        {
            return new MonsterLaserRequest(false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        var objectId = reader.ReadUInt16();
        var row = reader.ReadByte();
        var col = reader.ReadByte();
        var ownerMarker = reader.ReadByte();
        var kind = reader.ReadByte();
        var direction = reader.ReadByte();
        var color = reader.ReadByte();
        var width = reader.ReadByte();
        var length = reader.ReadByte();
        var durationMs = reader.ReadInt32();
        return new MonsterLaserRequest(
            ownerMarker == 9, objectId, row, col, ownerMarker,
            kind, direction, color, width, length, durationMs);
    }
}

public sealed class MonsterLaserHandler(GameContext game) : IPacketHandler<MonsterLaserRequest>
{
    public void Handle(ClientSession session, MonsterLaserRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnLaser(
                request.ObjectId, request.Row, request.Col, request.Kind, request.Direction,
                request.Color, request.Width, request.Length, request.DurationMs);
        }
    }
}

// C→S op 168 (`sub_58BA44`)：海星壳被踢出 → 原样透传 18B 进 S→C op 151 event 22。
// 载荷：E2(objId) + 18B(E1(dir) E4(fromX) E4(fromY) E4(endX) E4(endY) E1(slot))（20B）。
public sealed record MonsterKickRequest(bool IsWellFormed, int ObjectId, byte[] Payload)
    : IInboundPacket<MonsterKickRequest>
{
    public static MonsterKickRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 20)
        {
            return new MonsterKickRequest(false, 0, []);
        }

        var objectId = reader.ReadUInt16();
        var payload = reader.ReadRawBytes(18);
        return new MonsterKickRequest(true, objectId, payload);
    }
}

public sealed class MonsterKickHandler(GameContext game) : IPacketHandler<MonsterKickRequest>
{
    public void Handle(ClientSession session, MonsterKickRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnKick(
                request.ObjectId, request.Payload, session);
        }
    }
}

// C→S op 169 (`sub_586107`)：怪物被玩家水柱命中通知（7 处调用，静默消费防未知包日志）。
// 载荷：E2(objId) E1(attackerSlot)（3B）。
public sealed record MonsterHitRequest(bool IsWellFormed, int ObjectId, int AttackerSlot)
    : IInboundPacket<MonsterHitRequest>
{
    public static MonsterHitRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining != 3)
        {
            return new MonsterHitRequest(false, 0, 0);
        }

        return new MonsterHitRequest(true, reader.ReadUInt16(), reader.ReadByte());
    }
}

public sealed class MonsterHitHandler(GameContext game) : IPacketHandler<MonsterHitRequest>
{
    public void Handle(ClientSession session, MonsterHitRequest request)
    {
        _ = game;
        if (request.IsWellFormed)
        {
            MonsterHandlerSupport.ActiveMonsterController(session)?.OnHit(
                request.ObjectId, request.AttackerSlot);
        }
    }
}
