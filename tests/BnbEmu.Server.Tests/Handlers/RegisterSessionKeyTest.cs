using BnbEmu.Server.Codec;
using BnbEmu.Server.Handlers;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 RegisterSessionKeyTest：C→S op 297 会话密钥登记，完整消费、不回包、残包不抛。
public sealed class RegisterSessionKeyTest
{
    [Fact]
    public void DecodeRealBody()
    {
        // 抓包实测 body: E2(4) + 令牌(F0 AE 35 F3) + E1(1)，令牌明文为 "ffdf"。
        var raw = new byte[] { 0xA5, 0x6D, 0xF0, 0xAE, 0x35, 0xF3, 0x5B };
        var request = Payloads.Parse<RegisterSessionKeyRequest>(raw);
        Assert.Equal("ffdf", SsdCodec.DecodeName(request.Token));
        Assert.Equal(1, request.Kind);
        Assert.DoesNotContain("ffdf", request.ToString());
    }

    [Fact]
    public void EmptyKeyAndShortBodyDoNotThrow()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(7215, "ffdf");
        var handler = new RegisterSessionKeyHandler(ctx.Game);

        var empty = Payloads.Parse<RegisterSessionKeyRequest>([0xA5, 0x69, 0x5A]);
        Assert.Empty(empty.Token);
        Assert.Equal(0, empty.Kind);
        handler.Handle(session, empty);

        // 残包（只有串长）不能抛异常断线。
        var shortRequest = Payloads.Parse<RegisterSessionKeyRequest>([0xA5, 0x6D]);
        handler.Handle(session, shortRequest);
        Assert.Empty(session.SentPackets);
    }
}
