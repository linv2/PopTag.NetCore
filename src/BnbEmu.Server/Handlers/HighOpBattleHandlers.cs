using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a 类 >130 未覆盖 C→S opcode 补齐：局内段 op 135-176，共 19 个（REA 定性 2026-12-11）。
// 对照全部真机日志本批 125 个全部从未出现，故全部 DEBUG 审计消费（复用
// LowOpLoginHandlers 的 auditLowOp 骨架）：将来真机触发时留下可读日志。
// 语义/回应格式未钉死的一律不猜回应；带等待锁的已在各注释标明。
// 字符串（含密码/聊天等敏感串）只记长度不落明文；变长尾部只记剩余字节数。

// op 135 UnknownOp135Req：局内按槽位刷出32字节排队记录（组包 0x539e63）。
// payload 前缀 E1 E2 E4 E4 E4 E4 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：rec各字段含义、门控、应答未钉死。
public sealed record UnknownOp135Request(int Unknown0, int Unknown1, int Unknown2, int Unknown3, int Unknown4, int Unknown5, int Unknown6, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp135Request>
{
    public static UnknownOp135Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        var unknown4 = -1;
        var unknown5 = -1;
        var unknown6 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
            unknown2 = AuditParse.Int32OrNeg(ref reader);
            unknown3 = AuditParse.Int32OrNeg(ref reader);
            unknown4 = AuditParse.Int32OrNeg(ref reader);
            unknown5 = AuditParse.Int32OrNeg(ref reader);
            unknown6 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp135Request(unknown0, unknown1, unknown2, unknown3, unknown4, unknown5, unknown6, reader.Remaining, totalLength, true);
        }

        return new UnknownOp135Request(unknown0, unknown1, unknown2, unknown3, unknown4, unknown5, unknown6, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp135Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp135Request>
{
    public void Handle(ClientSession session, UnknownOp135Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp135", 135, "局内按槽位刷出32字节排队记录",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} f4={request.Unknown4} f5={request.Unknown5} f6={request.Unknown6} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 138 UnknownOp138Req：局内按槽位批量刷出字节对列表（组包 0x53c6f6）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：字节对语义、应答未钉死,审计只解前缀。
public sealed record UnknownOp138Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp138Request>
{
    public static UnknownOp138Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp138Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp138Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp138Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp138Request>
{
    public void Handle(ClientSession session, UnknownOp138Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp138", 138, "局内按槽位批量刷出字节对列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 139 BombExplosionReportReq：水泡爆炸波及后上报被毁格子等列表（组包 0x56d55e）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：两组列表字段顺序/第二组含义未钉死,审计只解前缀。
public sealed record BombExplosionReportRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BombExplosionReportRequest>
{
    public static BombExplosionReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BombExplosionReportRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new BombExplosionReportRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class BombExplosionReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BombExplosionReportRequest>
{
    public void Handle(ClientSession session, BombExplosionReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BombExplosionReport", 139, "水泡爆炸波及后上报被毁格子等列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 140 BattleSceneReadyReq：局内场景初始化/就绪上报16位值（组包 0x56bf3d）。
// payload 前缀 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E2是地图编号还是阶段值、应答未钉死。
public sealed record BattleSceneReadyRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BattleSceneReadyRequest>
{
    public static BattleSceneReadyRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BattleSceneReadyRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new BattleSceneReadyRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class BattleSceneReadyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BattleSceneReadyRequest>
{
    public void Handle(ClientSession session, BattleSceneReadyRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BattleSceneReady", 140, "局内场景初始化/就绪上报16位值",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 143 UnknownOp143Req：上报编号构造字符串及两数值（组包 0x65fe0a）。
// payload 前缀 S E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：字符串来源/敏感程度、参数含义未钉死,只记长度。
public sealed record UnknownOp143Request(int String0Length, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp143Request>
{
    public static UnknownOp143Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp143Request(string0Length, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp143Request(string0Length, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp143Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp143Request>
{
    public void Handle(ClientSession session, UnknownOp143Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp143", 143, "上报编号构造字符串及两数值",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 144 PlayerSlotRemoveReportReq：局内清理/结束逐槽上报槽位移除或结算（组包 0x56be0f等8处）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：移除/离场/结算哪种、门控含义未钉死。
public sealed record PlayerSlotRemoveReportRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<PlayerSlotRemoveReportRequest>
{
    public static PlayerSlotRemoveReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new PlayerSlotRemoveReportRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new PlayerSlotRemoveReportRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class PlayerSlotRemoveReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<PlayerSlotRemoveReportRequest>
{
    public void Handle(ClientSession session, PlayerSlotRemoveReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "PlayerSlotRemoveReport", 144, "局内清理/结束逐槽上报槽位移除或结算",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 145 BattlePlayerHitReportReq：本地玩家受击上报槽位与存活标志（组包 0x58c7fa）。
// payload 前缀 E1 E1 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：param含义、死亡时附带E4含义未钉死。
public sealed record BattlePlayerHitReportRequest(int Unknown0, int Unknown1, int Unknown2, int Unknown3, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BattlePlayerHitReportRequest>
{
    public static BattlePlayerHitReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
            unknown3 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BattlePlayerHitReportRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, true);
        }

        return new BattlePlayerHitReportRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, false);
    }
}

public sealed class BattlePlayerHitReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BattlePlayerHitReportRequest>
{
    public void Handle(ClientSession session, BattlePlayerHitReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BattlePlayerHitReport", 145, "本地玩家受击上报槽位与存活标志",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 146 UnknownOp146Req：单字节常量1上报（组包 0x54804c）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：调用场景、应答未钉死。
public sealed record UnknownOp146Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp146Request>
{
    public static UnknownOp146Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp146Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp146Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp146Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp146Request>
{
    public void Handle(ClientSession session, UnknownOp146Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp146", 146, "单字节常量1上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 163 UnknownOp163Req：上报当前索引与一个值并置标志（组包 0x4bc1a5）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：所属系统、字段含义未钉死。
public sealed record UnknownOp163Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp163Request>
{
    public static UnknownOp163Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp163Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp163Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp163Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp163Request>
{
    public void Handle(ClientSession session, UnknownOp163Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp163", 163, "上报当前索引与一个值并置标志",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 164 UnknownOp164Req：空包上报并清标志,疑op163系统关闭/重置（组包 0x4bbfa5）。
// payload 前缀 空包（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：所属系统及配对关系未钉死。
public sealed record UnknownOp164Request(int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp164Request>
{
    public static UnknownOp164Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        try
        {
        }
        catch (ProtocolException)
        {
            return new UnknownOp164Request(reader.Remaining, totalLength, true);
        }

        return new UnknownOp164Request(reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp164Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp164Request>
{
    public void Handle(ClientSession session, UnknownOp164Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp164", 164, "空包上报并清标志,疑op163系统关闭/重置",
            request.ParseFailed ? "payload解析失败" : $"rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 165 BattleEventReportReq：局内多子类型事件上报（组包 0x5b3b55等5处）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：子类型0/1/3/4/5语义、子类型4 Buffer编码未钉死,审计只解前缀。
public sealed record BattleEventReportRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<BattleEventReportRequest>
{
    public static BattleEventReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new BattleEventReportRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new BattleEventReportRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class BattleEventReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BattleEventReportRequest>
{
    public void Handle(ClientSession session, BattleEventReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "BattleEventReport", 165, "局内多子类型事件上报",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 166 SyncStateSnapshotReportReq：同步对象登记后上报本地状态快照（组包 0x553874）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：id8/9对象类型、快照Buffer编码未钉死,审计只解前缀。
public sealed record SyncStateSnapshotReportRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<SyncStateSnapshotReportRequest>
{
    public static SyncStateSnapshotReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SyncStateSnapshotReportRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new SyncStateSnapshotReportRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class SyncStateSnapshotReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SyncStateSnapshotReportRequest>
{
    public void Handle(ClientSession session, SyncStateSnapshotReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "SyncStateSnapshotReport", 166, "同步对象登记后上报本地状态快照",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 167 WelcomeTutorialTriggerReq：欢迎/新手脚本条件满足上报分支编号（组包 0x5509e3）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：0/1分支含义、应答/奖励未钉死。
public sealed record WelcomeTutorialTriggerRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<WelcomeTutorialTriggerRequest>
{
    public static WelcomeTutorialTriggerRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new WelcomeTutorialTriggerRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new WelcomeTutorialTriggerRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class WelcomeTutorialTriggerHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<WelcomeTutorialTriggerRequest>
{
    public void Handle(ClientSession session, WelcomeTutorialTriggerRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "WelcomeTutorialTrigger", 167, "欢迎/新手脚本条件满足上报分支编号",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 170 UnknownOp170Req：上报对象标识与参数(中间常量3)（组包 0x584c85）。
// payload 前缀 E2 E2 E2（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：字段含义未钉死。
public sealed record UnknownOp170Request(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp170Request>
{
    public static UnknownOp170Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.UInt16OrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
            unknown2 = AuditParse.UInt16OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp170Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp170Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp170Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp170Request>
{
    public void Handle(ClientSession session, UnknownOp170Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp170", 170, "上报对象标识与参数(中间常量3)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 171 TileCoordListReportReq：上报矩形区域格子坐标列表（组包 0x54ec76）。
// payload 前缀 E1 E2 E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：首E1/两E2含义、坐标用途未钉死,审计只解前缀。
public sealed record TileCoordListReportRequest(int Unknown0, int Unknown1, int Unknown2, int Unknown3, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<TileCoordListReportRequest>
{
    public static TileCoordListReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        var unknown3 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.UInt16OrNeg(ref reader);
            unknown2 = AuditParse.UInt16OrNeg(ref reader);
            unknown3 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new TileCoordListReportRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, true);
        }

        return new TileCoordListReportRequest(unknown0, unknown1, unknown2, unknown3, reader.Remaining, totalLength, false);
    }
}

public sealed class TileCoordListReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TileCoordListReportRequest>
{
    public void Handle(ClientSession session, TileCoordListReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "TileCoordListReport", 171, "上报矩形区域格子坐标列表",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} f3={request.Unknown3} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 173 EmptySectorTilePickReq：随机挑无玩家扇区上报首个格子坐标（组包 0x5b7b45）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：坐标用途未钉死。
public sealed record EmptySectorTilePickRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<EmptySectorTilePickRequest>
{
    public static EmptySectorTilePickRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new EmptySectorTilePickRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new EmptySectorTilePickRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class EmptySectorTilePickHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<EmptySectorTilePickRequest>
{
    public void Handle(ClientSession session, EmptySectorTilePickRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "EmptySectorTilePick", 173, "随机挑无玩家扇区上报首个格子坐标",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 174 TileCoordReportReq：上报单个/批量打包格子坐标（组包 0x56229e/0x5b8b85）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：两型变体、E2字段与坐标用途未钉死,审计只解前缀。
public sealed record TileCoordReportRequest(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<TileCoordReportRequest>
{
    public static TileCoordReportRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new TileCoordReportRequest(unknown0, reader.Remaining, totalLength, true);
        }

        return new TileCoordReportRequest(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class TileCoordReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TileCoordReportRequest>
{
    public void Handle(ClientSession session, TileCoordReportRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "TileCoordReport", 174, "上报单个/批量打包格子坐标",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 175 UnknownOp175Req：对分类下槽位执行动作0-3（组包 0x541f8b/0x54281e）。
// payload 前缀 E1 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：有。⚠ 有等待锁/防重发标志，不回应可能卡 UI，真机出现时优先补真实回应。未钉死点：分类/槽位/action语义未钉死;发送后置防重发标志疑待回应。
public sealed record UnknownOp175Request(int Unknown0, int Unknown1, int Unknown2, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp175Request>
{
    public static UnknownOp175Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        var unknown2 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
            unknown2 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp175Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, true);
        }

        return new UnknownOp175Request(unknown0, unknown1, unknown2, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp175Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp175Request>
{
    public void Handle(ClientSession session, UnknownOp175Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp175", 175, "对分类下槽位执行动作0-3(有等待锁)",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} f2={request.Unknown2} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 176 UnknownOp176Req：对话框结果非2时发送单字节请求（组包 0x558ee1）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E1取值与对话框语义未钉死。
public sealed record UnknownOp176Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp176Request>
{
    public static UnknownOp176Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp176Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp176Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp176Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp176Request>
{
    public void Handle(ClientSession session, UnknownOp176Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp176", 176, "对话框结果非2时发送单字节请求",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}
