using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 原 LowOpHandlerCompletionTest 移植：低段 41 个 opcode 全部绑定、
// 审计 handler 对合法形状（含变体）与截断/畸形 payload 不抛异常、不回包。
// 合法形状按原测试逐 op 转录（E1=WriteByte、E2=WriteUInt16、E4=WriteInt32、
// Str=WriteString、CipherStr=WriteCipherString）。
public sealed class LowOpHandlerCompletionTest
{
    private static readonly int[] TargetOps =
    [
        3, 12, 13, 14, 22, 23, 24, 32, 33, 34, 35, 36, 43, 45, 46, 47, 48, 49,
        50, 51, 52, 53, 54, 71, 72, 79, 91, 93, 94, 96, 98, 99, 100, 104,
        113, 120, 122, 123, 128, 129, 130,
    ];

    [Fact]
    public void TargetOpsAllBound()
    {
        Assert.Equal(41, TargetOps.Length);
        using var ctx = new BattleHandlerTestContext();
        foreach (var op in TargetOps)
        {
            Assert.True(ctx.Registry.TryGetHandler(op, out _, out _), $"op {op} 未绑定 Handler");
        }
    }

    [Fact]
    public void AuditHandlersTolerateLegalShapesWithoutReply()
    {
        using var ctx = new BattleHandlerTestContext();
        foreach (var (op, payload) in LegalShapes())
        {
            ctx.Dispatch(op, payload);
        }

        Assert.Empty(ctx.Session.SentPackets);
    }

    [Fact]
    public void AuditHandlersTolerateTruncatedAndMalformedPayloadsWithoutReply()
    {
        using var ctx = new BattleHandlerTestContext();
        var malformedString = Payloads.Build(w => { w.WriteUInt16(30000); w.WriteByte(0x41); });
        var hugeCount = Payloads.Build(w => { w.WriteByte(255); w.WriteUInt16(65535); });
        foreach (var op in TargetOps)
        {
            ctx.Dispatch(op, []);
            ctx.Dispatch(op, malformedString);
            ctx.Dispatch(op, hugeCount);
        }

        Assert.Empty(ctx.Session.SentPackets);
    }

    private static IEnumerable<(int Op, byte[] Payload)> LegalShapes()
    {
        static byte[] B(Action<PacketWriter> build) => Payloads.Build(build);

        // 登录/注册段
        yield return (3, B(w => { w.WriteString("NewChar1"); w.WriteByte(1); }));
        yield return (3, B(w => w.WriteString("NewChar1")));
        yield return (12, B(w => w.WriteString("CharA")));
        yield return (12, []);
        yield return (13, B(w =>
        {
            w.WriteByte(1);
            w.WriteString("Win10"); w.WriteString("CPU"); w.WriteString("16384");
            w.WriteString("12.0"); w.WriteString("GPU");
            w.WriteInt32(12345); w.WriteInt32(67);
        }));
        yield return (13, B(w => w.WriteByte(0)));
        yield return (14, []);
        yield return (32, B(w =>
        {
            w.WriteByte(2);
            w.WriteString("123456"); w.WriteByte(1); w.WriteInt32(100);
            w.WriteString("000000"); w.WriteByte(2); w.WriteInt32(200);
        }));
        yield return (33, B(w =>
        {
            w.WriteByte(1); w.WriteByte(0x5A);
            w.WriteCipherString("CharA"); w.WriteCipherString("accA");
            w.WriteString("123456"); w.WriteByte(1);
        }));
        yield return (34, B(w => { w.WriteByte(0); w.WriteString("someid"); }));
        yield return (34, B(w => { w.WriteByte(1); w.WriteString("someptid"); }));
        yield return (35, B(w =>
        {
            w.WriteString("newid"); w.WriteString("secret"); w.WriteString("ptid");
            w.WriteString("s4"); w.WriteString("s5"); w.WriteByte(1);
            w.WriteString("s6"); w.WriteString("s7");
        }));
        yield return (36, B(w =>
        {
            w.WriteString("secret"); w.WriteString("ptid"); w.WriteByte(0);
        }));
        yield return (46, B(w =>
        {
            w.WriteString("a"); w.WriteString("b"); w.WriteString("c");
        }));
        yield return (47, B(w => { w.WriteString("realname"); w.WriteString("serial"); }));
        yield return (49, []);

        // 聊天/房间命令段
        yield return (22, B(w => { w.WriteString("Target"); w.WriteString("hello"); }));
        yield return (23, B(w =>
        {
            w.WriteUInt16(75); w.WriteInt32(1); w.WriteString("Target"); w.WriteByte(1);
        }));
        yield return (23, B(w =>
        {
            w.WriteUInt16(75); w.WriteInt32(1); w.WriteString("Target");
        }));
        yield return (24, B(w => { w.WriteByte(1); w.WriteString("Someone"); }));
        yield return (48, B(w =>
        {
            w.WriteInt32(42); w.WriteByte(1); w.WriteString("guild hi");
        }));
        yield return (72, B(w =>
        {
            w.WriteByte(0); w.WriteByte(3); w.WriteByte(2);
            w.WriteString("line1"); w.WriteString("line2"); w.WriteByte(1);
        }));
        yield return (93, B(w => w.WriteString("NewRoomName")));
        yield return (96, B(w => w.WriteString("channel hi")));

        // 物品锁段
        yield return (50, B(w =>
        {
            w.WriteByte(1); w.WriteUInt16(3);
            w.WriteString("lockpw"); w.WriteString("answer");
        }));
        yield return (51, B(w => { w.WriteByte(0); w.WriteByte(2); w.WriteString("lockpw"); }));
        yield return (51, B(w => { w.WriteByte(2); w.WriteByte(2); w.WriteString("lockpw"); }));
        yield return (52, B(w => { w.WriteByte(0); w.WriteString("newpw"); }));
        yield return (53, B(w =>
        {
            w.WriteByte(0); w.WriteUInt16(3); w.WriteString("answer");
        }));

        // 杂项段
        yield return (43, B(w => { w.WriteByte(1); w.WriteInt32(5); w.WriteInt32(3); }));
        yield return (45, B(w => { w.WriteByte(1); w.WriteInt32(5); w.WriteInt32(3); }));
        yield return (54, B(w =>
        {
            w.WriteByte(0); w.WriteByte(2);
            w.WriteRawByte(1); w.WriteRawBytes([100, 0]);
            w.WriteRawByte(3); w.WriteRawBytes([200, 0]);
        }));
        yield return (71, B(w => w.WriteByte(1)));
        yield return (79, B(w => w.WriteUInt16(20)));
        yield return (91, B(w => { w.WriteInt32(91002); w.WriteByte(1); }));
        yield return (94, B(w =>
        {
            w.WriteByte(2); w.WriteByte(1); w.WriteByte(0); w.WriteUInt16(7);
        }));
        yield return (98, B(w =>
        {
            w.WriteByte(1); w.WriteUInt16(2);
            w.WriteInt32(1); w.WriteInt32(2); w.WriteInt32(3);
            w.WriteInt32(4); w.WriteInt32(5); w.WriteInt32(6);
        }));
        yield return (99, B(w => w.WriteByte(3)));
        yield return (100, B(w => w.WriteString("nexonpw")));
        yield return (104, B(w =>
        {
            w.WriteString("BadUser"); w.WriteUInt16(0x400); w.WriteByte(7);
            w.WriteString("reason"); w.WriteString("");
        }));
        yield return (113, B(w =>
        {
            w.WriteUInt16(10); w.WriteUInt16(20); w.WriteUInt16(3);
            w.WriteByte(1); w.WriteByte(2); w.WriteByte(3);
            w.WriteByte(4); w.WriteByte(5); w.WriteByte(6);
        }));
        yield return (120, B(w =>
        {
            w.WriteUInt16(3); w.WriteUInt16(1); w.WriteInt32(99);
            w.WriteUInt16(4); w.WriteUInt16(5);
        }));
        yield return (120, B(w => { w.WriteUInt16(2); w.WriteUInt16(99); }));
        yield return (122, B(w =>
        {
            w.WriteByte(1); w.WriteByte(2); w.WriteByte(3); w.WriteByte(4);
        }));
        yield return (123, B(w => { w.WriteByte(0); w.WriteString("text"); }));
        yield return (128, B(w => w.WriteByte(1)));
        yield return (129, B(w => { w.WriteByte(0); w.WriteByte(1); w.WriteByte(2); }));
        yield return (130, B(w => w.WriteByte(1)));
    }
}
