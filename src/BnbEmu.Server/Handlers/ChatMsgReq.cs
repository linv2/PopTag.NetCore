using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 18：聊天发言。body = E1(chatType) + E1(1，观测恒为 1、语义未定) + 令牌串(文字)。
// chatType 0 = 全体频道，1 = 队伍；文字已套角色名令牌变换，必须走 DecodeTokenStr 解码，
// 不能按明文串读（令牌字节经码表解码后就不是原字节了）。
// 客户端不做本地回显，需服务端回传显示包：全体 → S→C op 21 ChatMessage，队伍 → op 23 TeamChatMessage。
// debugMode 下先尝试调试命令分发，命中则不再广播。
public sealed record ChatMsgRequest(int ChatType, int Reserved, string Text) : IInboundPacket<ChatMsgRequest>
{
    public static ChatMsgRequest Parse(ref PacketReader reader)
    {
        var chatType = reader.ReadByte();
        var reserved = reader.ReadByte();
        var text = reader.ReadTokenString();
        return new ChatMsgRequest(chatType, reserved, text);
    }
}

public sealed class ChatMsgHandler(GameContext game, ILogger<ChatMsgHandler>? logger = null)
    : IPacketHandler<ChatMsgRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ChatMsgHandler>.Instance;

    public void Handle(ClientSession session, ChatMsgRequest request)
    {
        _logger.LogInformation("[ChatMsgReq] 收到聊天 type={ChatType} 文字=\"{Text}\"", request.ChatType, request.Text);

        if (!(game.Config.DebugMode && ChatDebugCommands.Dispatch(game, session, request.Text)))
        {
            BroadcastChat(session, request.ChatType, request.Text);
        }
    }

    // 将聊天广播回客户端显示：在房间/对局内广播给房间成员（队伍模式仅同 color 队友）；
    // 在大厅/房间外广播给当前大厅活跃连接（包含发送者自身）。
    private void BroadcastChat(ClientSession session, int chatType, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var senderName = HandlerSupport.Player(game, session)?.CharName is { Length: > 0 } name
            ? name
            : "Player";
        var room = HandlerSupport.RoomOf(session);
        var inRoom = room is not null && room.UniqueClients.Contains(session);

        OutboundPacket packet;
        IReadOnlyList<ClientSession> targets;
        if (chatType == 1)
        {
            packet = new TeamChatMessagePacket(SenderName: senderName, Text: text);
            targets = inRoom ? TeamRecipients(room!, session) : [session];
        }
        else
        {
            packet = new ChatMessagePacket(SenderName: senderName, Text: text);
            targets = inRoom
                ? room!.UniqueClients.ToArray()
                : game.LobbyClients().Append(session).Distinct().ToArray();
        }

        foreach (var target in targets.Where(t => t.IsConnected))
        {
            target.Send(packet);
        }
    }

    private static IReadOnlyList<ClientSession> TeamRecipients(Game.Room room, ClientSession sender)
    {
        var senderSlot = room.Slots.FirstOrDefault(s => ReferenceEquals(s.HumanClient, sender));
        if (senderSlot is null)
        {
            return [sender];
        }

        var teammates = room.Slots
            .Where(s => s.Color == senderSlot.Color)
            .Select(s => s.HumanClient)
            .OfType<ClientSession>()
            .Distinct()
            .ToList();
        if (!teammates.Contains(sender))
        {
            teammates.Add(sender);
        }

        return teammates;
    }
}
