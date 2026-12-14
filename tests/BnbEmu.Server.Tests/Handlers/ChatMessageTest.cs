using BnbEmu.Server.Handlers;
using BnbEmu.Server.Packets;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 ChatMessageTest 中 handler 相关用例：大厅广播范围、空白忽略、调试命令不广播。
public sealed class ChatMessageTest
{
    private static ChatMsgRequest Chat(string text, int kind = 0) =>
        Payloads.Parse<ChatMsgRequest>(Payloads.Build(w =>
        {
            w.WriteByte(kind);
            w.WriteByte(1); // 保留字节（原版观测恒为 1）
            w.WriteTokenString(text);
        }));

    [Fact]
    public void LobbyChatBroadcastsOnlyToLobbyClients()
    {
        using var ctx = new HandlerTestContext();
        var sender = ctx.NewSession(95001, "chatter");
        var lobbyPeer = ctx.NewSession(95002, "lobby_peer");
        var shopPeer = ctx.NewSession(95003, "shop_peer");
        sender.Stage = 11;
        lobbyPeer.Stage = 11;
        shopPeer.Stage = 14;

        new ChatMsgHandler(ctx.Game).Handle(sender, Chat("hello lobby"));

        var packet = Assert.IsType<ChatMessagePacket>(Assert.Single(sender.SentPackets));
        Assert.Equal("chatter", packet.SenderName);
        Assert.Equal("hello lobby", packet.Text);
        Assert.Single(lobbyPeer.SentPackets);
        Assert.Empty(shopPeer.SentPackets);
    }

    [Fact]
    public void BlankChatIgnored()
    {
        using var ctx = new HandlerTestContext();
        var sender = ctx.NewSession(95004, "quiet");
        sender.Stage = 11;

        new ChatMsgHandler(ctx.Game).Handle(sender, Chat("   "));
        Assert.Empty(sender.SentPackets);
    }

    [Fact]
    public void JoinSessionSendsOpenSourceSystemNotice()
    {
        using var ctx = new HandlerTestContext();
        var session = ctx.NewSession(95005, "notice_user");

        new JoinSessionHandler(ctx.Game).Handle(session, new JoinSessionRequest());

        Assert.Contains(session.SentPackets, p =>
            p is ChatSystemNoticePacket notice &&
            notice.Text.Contains("开源", StringComparison.Ordinal));
    }
}
