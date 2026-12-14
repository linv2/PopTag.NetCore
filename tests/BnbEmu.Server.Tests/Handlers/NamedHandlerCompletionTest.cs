using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 原 NamedHandlerCompletionTest 中本模块部分移植：16 个目标 opcode 里
// op 4/5/8/30（LoginMisc）与 op 158~162（激战物件审计）归本模块，
// 其余 op 65/68/70/82/102/103/105 由大厅/房间/用户模块覆盖。
// 审计 handler 对合法形状 payload 不抛异常、不回包（形状按原测试转录）。
public sealed class NamedHandlerCompletionTest
{
    private static readonly int[] TargetOps = [4, 5, 8, 30, 158, 159, 160, 161, 162];

    [Fact]
    public void TargetOpsAllBound()
    {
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

        // op4 形状 A / 形状 B
        ctx.Dispatch(4, Payloads.Build(w =>
        {
            w.WriteCipherString("NewChar1"); w.WriteByte(0);
            w.WriteCipherString(""); w.WriteByte(0);
        }));
        ctx.Dispatch(4, Payloads.Build(w =>
        {
            w.WriteCipherString("newid"); w.WriteCipherString("secret");
            w.WriteCipherString("a@b.c"); w.WriteCipherString("name");
            w.WriteCipherString(""); w.WriteByte(1);
        }));

        // op5 模式 2 双人
        ctx.Dispatch(5, Payloads.Build(w =>
        {
            w.WriteByte(2);
            w.WriteCipherString("CharA"); w.WriteCipherString("accA"); w.WriteByte(0);
            w.WriteCipherString("CharB"); w.WriteCipherString("accB"); w.WriteByte(4);
        }));

        // op8 崩溃日志（内容不落日志）、op30 NexonClub ID/密码（密码不落日志）
        ctx.Dispatch(8, Payloads.Build(w => w.WriteCipherString("crash dump text")));
        ctx.Dispatch(30, Payloads.Build(w =>
        {
            w.WriteCipherString("clubid"); w.WriteCipherString("clubpw");
        }));

        // op158 空包 / 159 坐标应答 / 160 cmd5 cmd7 cmd11 / 161 动作 / 162 上报
        ctx.Dispatch(158, []);
        ctx.Dispatch(159, Payloads.Build(w =>
        {
            w.WriteByte(1); w.WriteByte(42); w.WriteUInt16(320); w.WriteUInt16(240);
        }));
        ctx.Dispatch(160, Payloads.Build(w =>
        {
            w.WriteUInt16(5); w.WriteByte(0);
            w.WriteUInt16(99); w.WriteUInt16(100); w.WriteUInt16(200);
        }));
        ctx.Dispatch(160, Payloads.Build(w =>
        {
            w.WriteUInt16(7); w.WriteByte(1); w.WriteUInt16(99); w.WriteByte(1);
        }));
        ctx.Dispatch(160, Payloads.Build(w =>
        {
            w.WriteUInt16(11); w.WriteByte(0); w.WriteByte(1);
            w.WriteUInt16(10); w.WriteUInt16(20); w.WriteByte(0); w.WriteByte(0);
        }));
        ctx.Dispatch(161, Payloads.Build(w =>
        {
            w.WriteUInt16(99); w.WriteUInt16(11); w.WriteUInt16(1);
            w.WriteUInt16(2); w.WriteUInt16(30); w.WriteUInt16(40);
        }));
        ctx.Dispatch(162, Payloads.Build(w =>
        {
            w.WriteByte(0); w.WriteUInt16(3); w.WriteUInt16(4);
        }));

        Assert.Empty(ctx.Session.SentPackets);
    }
}
