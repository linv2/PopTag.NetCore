using System.Buffers;
using BnbEmu.Server.Handlers.Battle;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 激战 handler 解码层移植：原 BombHitReqTest / ThrowDartReqTest / BombMoveTest /
// SetBomberEventTest / AirplaneDropTest / RemoteBombTest / DartDetonationTest /
// MapEventSyncTest 中属于 handler/实体解码与 opcode 绑定的断言。
// 依赖 BattleSession 棋盘推进的集成断言（踢泡位移、连锁引爆、遥控引信、
// 空投落地、回房链等）属 Game 核心测试，不在此重复；此处断言实体字段、
// 宽容语义（短包/尾随静默丢弃）与无房间时 handler 不回包不抛异常。
public sealed class BattleHandlerDecodeTest
{
    [Fact]
    public void BattleOpcodesBound()
    {
        using var ctx = new BattleHandlerTestContext();
        (int Op, string Name)[] expected =
        [
            (106, "SetBomberEventReq"), (107, "BombKickThrowReq"),
            (108, "BombHitReq"), (121, "ThrowDartReq"), (132, "AirplaneDropReq"),
        ];
        foreach (var (op, name) in expected)
        {
            Assert.True(ctx.Registry.TryGetHandler(op, out var registered, out _),
                $"op {op} 未注册");
            Assert.Equal(name, registered);
        }
    }

    // 原 BombHitReqTest 真实样本：objId 540、grid(6,5)、delay 96ms，完整消费。
    [Fact]
    public void BombHitDecodesRealSample()
    {
        var request = Payloads.Parse<BombHitRequest>(Payloads.Hex("A7 75 5C 5F A5 09"));
        Assert.True(request.IsWellFormed);
        Assert.Equal(540, request.TargetObjectId);
        Assert.Equal(6, request.GridX);
        Assert.Equal(5, request.GridY);
        Assert.Equal(96, request.DelayMs);
    }

    [Fact]
    public void BombHitShortBodyDroppedTrailingIgnored()
    {
        Assert.False(Payloads.ParsePartial<BombHitRequest>(
            Payloads.Hex("A7 75 5C")).IsWellFormed);
        // 尾随字节忽略（RestLength 记录），不影响解码。
        var trailing = Payloads.ParsePartial<BombHitRequest>(
            Payloads.Hex("A7 75 5C 5F A5 09 5A"));
        Assert.True(trailing.IsWellFormed);
        Assert.Equal(1, trailing.RestLength);
    }

    // 原 ThrowDartReqTest 真实样本：reserved 0、起点 (40,480)px、dir 1、range 40px。
    [Fact]
    public void ThrowDartDecodesRealSample()
    {
        var request = Payloads.Parse<ThrowDartRequest>(
            Payloads.Hex("5A A5 41 A4 89 5B A5 41"));
        Assert.True(request.IsWellFormed);
        Assert.Equal(0, request.Reserved);
        Assert.Equal(40, request.StartPixelX);
        Assert.Equal(480, request.StartPixelY);
        Assert.Equal(1, request.Direction);
        Assert.Equal(40, request.RangePx);
    }

    [Fact]
    public void ThrowDartShortBodyDroppedTrailingIgnored()
    {
        Assert.False(Payloads.ParsePartial<ThrowDartRequest>(
            Payloads.Hex("5A A5 41")).IsWellFormed);
        var trailing = Payloads.ParsePartial<ThrowDartRequest>(
            Payloads.Hex("5A A5 41 A4 89 5B A5 41 5A"));
        Assert.True(trailing.IsWellFormed);
        Assert.Equal(1, trailing.RestLength);
    }

    // 原 BombMoveTest 踢泡样本：kind=6 slot=0 bombId=20 (2,3)->(2,4) ms=1000。
    [Fact]
    public void BombKickThrowDecodesRealKickBody()
    {
        var request = Payloads.Parse<BombKickThrowRequest>(
            Payloads.Hex("3A A5 7D 58 59 58 5E A6 81"));
        Assert.True(request.IsWellFormed);
        Assert.Equal(6, request.Kind);
        Assert.Equal(0, request.SlotId);
        Assert.Equal(20, request.BombId);
        Assert.Equal(2, request.FromX);
        Assert.Equal(3, request.FromY);
        Assert.Equal(2, request.ToX);
        Assert.Equal(4, request.ToY);
        Assert.Equal(1000, request.MoveDurationMs);
    }

    // 原 BombMoveTest 触碰推行样本：kind=0 bombId=250 (7,9)->(7,11) ms=1790。
    [Fact]
    public void BombKickThrowDecodesTouchPushBody()
    {
        var request = Payloads.Parse<BombKickThrowRequest>(
            Payloads.Hex("5A A5 93 5D 53 5D 51 A3 97"));
        Assert.True(request.IsWellFormed);
        Assert.Equal(0, request.Kind);
        Assert.Equal(250, request.BombId);
        Assert.Equal(7, request.FromX);
        Assert.Equal(9, request.FromY);
        Assert.Equal(7, request.ToX);
        Assert.Equal(11, request.ToY);
        Assert.Equal(1790, request.MoveDurationMs);
    }

    [Fact]
    public void BombKickThrowShortBodyDoesNotThrow()
    {
        Assert.False(Payloads.ParsePartial<BombKickThrowRequest>(
            Payloads.Hex("3A A5 7D")).IsWellFormed);
        using var ctx = new BattleHandlerTestContext();
        ctx.Dispatch(107, Payloads.Hex("3A A5 7D"));
        Assert.Empty(ctx.Session.SentPackets);
    }

    // 原 SetBomberEventTest：坦克发射泡 flags 0x27 带落点扩展；
    // 标志置位但扩展缺失时落点退回发射点；截断包静默丢弃不回包。
    [Fact]
    public void SetBomberEventDecodesLaunchedBombWithLanding()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteByte(0); w.WriteInt32(40);
            w.WriteByte(10); w.WriteByte(1); w.WriteByte(0); w.WriteByte(0x27);
            w.WriteByte(10); w.WriteByte(12); w.WriteByte(2); w.WriteUInt16(440);
        });
        var request = Payloads.Parse<SetBomberEventRequest>(payload);
        Assert.True(request.IsWellFormed);
        Assert.True(request.IsLaunchedBomb);
        Assert.False(request.IsRemoteBomb);
        Assert.Equal(7, request.Power);
        Assert.True(request.HasLandingData);
        Assert.Equal(10, request.LandingGridX);
        Assert.Equal(12, request.LandingGridY);
        Assert.Equal(2, request.LaunchDirection);
    }

    [Fact]
    public void SetBomberEventLaunchedFlagWithoutExtensionFallsBackToOrigin()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteByte(0); w.WriteInt32(40);
            w.WriteByte(10); w.WriteByte(1); w.WriteByte(0); w.WriteByte(0x27);
        });
        var request = Payloads.Parse<SetBomberEventRequest>(payload);
        Assert.True(request.IsWellFormed);
        Assert.False(request.HasLandingData);
        Assert.Equal(request.OriginGridX, request.LandingGridX);
        Assert.Equal(request.OriginGridY, request.LandingGridY);
    }

    [Fact]
    public void SetBomberEventTruncatedBodyIsSkippedWithoutBroadcast()
    {
        Assert.False(Payloads.ParsePartial<SetBomberEventRequest>(
            Payloads.Hex("A5 69 5A 96 CA")).IsWellFormed);
        using var ctx = new BattleHandlerTestContext();
        ctx.Dispatch(106, Payloads.Hex("A5 69 5A 96 CA"));
        Assert.Empty(ctx.Session.SentPackets);
    }

    // 原 RemoteBombTest handler 层：flags 0x40 遥控位识别（引信行为属 Game 核心）。
    [Fact]
    public void SetBomberEventRemoteFlagDecodes()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteByte(0); w.WriteInt32(40);
            w.WriteByte(2); w.WriteByte(3); w.WriteByte(0); w.WriteByte(0x41);
        });
        var request = Payloads.Parse<SetBomberEventRequest>(payload);
        Assert.True(request.IsRemoteBomb);
        Assert.False(request.IsLaunchedBomb);
        Assert.Equal(1, request.Power);
        // bombToken 不进 ToString（脱敏）。
        Assert.DoesNotContain("40", request.ToString());
    }

    // 原 AirplaneDropTest handler 层：线序 itemType,row,col；count/长度不符丢弃。
    [Fact]
    public void AirplaneDropDecodesTargetsInWireOrder()
    {
        var payload = Payloads.Build(w =>
        {
            w.WriteUInt16(176); w.WriteUInt16(29); w.WriteByte(2);
            w.WriteByte(11); w.WriteByte(3); w.WriteByte(4);
            w.WriteByte(5); w.WriteByte(6); w.WriteByte(7);
        });
        var request = Payloads.Parse<AirplaneDropRequest>(payload);
        Assert.True(request.IsWellFormed);
        Assert.Equal(176, request.SessionA);
        Assert.Equal(29, request.ThemeId);
        Assert.Equal(2, request.Targets.Count);
        Assert.Equal((11, 3, 4),
            (request.Targets[0].ItemType, request.Targets[0].Row, request.Targets[0].Col));
        Assert.Equal((5, 6, 7),
            (request.Targets[1].ItemType, request.Targets[1].Row, request.Targets[1].Col));
    }

    [Fact]
    public void AirplaneDropMalformedCountsAreDropped()
    {
        // count=0、count 超上限、条目字节数不恰好 3*count 都不下发。
        Assert.False(Payloads.ParsePartial<AirplaneDropRequest>(Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteUInt16(0); w.WriteByte(0);
        })).IsWellFormed);
        Assert.False(Payloads.ParsePartial<AirplaneDropRequest>(Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteUInt16(0); w.WriteByte(4);
            for (var i = 0; i < 12; i++) w.WriteByte(1);
        })).IsWellFormed);
        Assert.False(Payloads.ParsePartial<AirplaneDropRequest>(Payloads.Build(w =>
        {
            w.WriteUInt16(0); w.WriteUInt16(0); w.WriteByte(2);
            w.WriteByte(1); w.WriteByte(2); w.WriteByte(3);
        })).IsWellFormed);
    }

    // 原 MapEventSyncTest：S→C op172 抓包 body 逐字节一致，条目数决定长度。
    [Fact]
    public void MapEventSyncEncodingMatchesCapture()
    {
        var packet = new MapEventSyncPacket(176, 29, 1, 401, [new MapEventEntry()]);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        packet.Write(ref writer);
        Assert.Equal(
            Payloads.Hex("A5 D9 A5 74 5B 96 CA 52 04 5B 5A A5 69 5A 5A"),
            buffer.WrittenSpan.ToArray());
    }

    [Fact]
    public void MapEventSyncEntryCountDrivesLength()
    {
        var packet = new MapEventSyncPacket(176, 29, 1, 5203,
        [
            new MapEventEntry(DropCol: 5),
            new MapEventEntry(DropCol: 6),
            new MapEventEntry(DropCol: 7),
        ]);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        packet.Write(ref writer);
        // 头部 10B + 3 × 5B 条目。
        Assert.Equal(25, buffer.WrittenCount);
    }

    // 无房间时激战 handler 一律静默（原各集成测试的无 battle 分支）。
    [Fact]
    public void BattleHandlersWithoutRoomDoNotReplyOrThrow()
    {
        using var ctx = new BattleHandlerTestContext();
        ctx.Dispatch(108, Payloads.Hex("A7 75 5C 5F A5 09"));
        ctx.Dispatch(121, Payloads.Hex("5A A5 41 A4 89 5B A5 41"));
        ctx.Dispatch(107, Payloads.Hex("3A A5 7D 58 59 58 5E A6 81"));
        ctx.Dispatch(132, Payloads.Build(w =>
        {
            w.WriteUInt16(176); w.WriteUInt16(29); w.WriteByte(1);
            w.WriteByte(11); w.WriteByte(3); w.WriteByte(4);
        }));
        Assert.Empty(ctx.Session.SentPackets);
    }
}
