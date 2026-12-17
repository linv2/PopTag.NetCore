using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// a1 低段补齐：聊天/房间命令段 op 22/23/24/48/72/93/96。
// 背景与分档见 LowOpLoginHandlers.kt 文件头。聊天文本只记长度。

// op 22 WhisperByNameReq：按名字私聊（组包 0x4ebab9，聊天发送总入口 0x4eb22d）。
// payload Str(目标名) Str(文本)。与现有 Whisper:28 的分工未核实
// （疑 op 28 按 ID、op 22 按名字）。置信度高。
public sealed record WhisperByNameRequest(string Target, int TextLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<WhisperByNameRequest>
{
    public static WhisperByNameRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var target = "";
        var textLength = -1;
        try
        {
            target = AuditParse.StringOrEmpty(ref reader);
            textLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new WhisperByNameRequest(target, textLength, reader.Remaining, totalLength, true);
        }

        return new WhisperByNameRequest(target, textLength, reader.Remaining, totalLength, false);
    }
}

public sealed class WhisperByNameHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<WhisperByNameRequest>
{
    public void Handle(ClientSession session, WhisperByNameRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "WhisperByName", 22, "按名字私聊",
            request.ParseFailed ? "payload解析失败" : $"target='{request.Target}' textLen={request.TextLength}",
            request.TotalLength, session);
    }
}

// op 23 InviteUserReq：邀请用户进房（斜杠命令，组包 0x4f3abb 等四处）。
// payload E2(疑房间号) E4(疑房间/频道ID) Str(被邀请者) [E1(0/1) 可选尾随]。
// E2/E4/尾随 E1 含义未钉死。置信度高。
public sealed record InviteUserRequest(int Room, int Id, string Target, int Tail, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<InviteUserRequest>
{
    public static InviteUserRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var room = -1;
        var id = -1;
        var target = "";
        var tail = -1;
        try
        {
            room = AuditParse.UInt16OrNeg(ref reader);
            id = AuditParse.Int32OrNeg(ref reader);
            target = AuditParse.StringOrEmpty(ref reader);
            tail = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new InviteUserRequest(room, id, target, tail, reader.Remaining, totalLength, true);
        }

        return new InviteUserRequest(room, id, target, tail, reader.Remaining, totalLength, false);
    }
}

public sealed class InviteUserHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<InviteUserRequest>
{
    public void Handle(ClientSession session, InviteUserRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "InviteUser", 23, "邀请用户进房",
            request.ParseFailed ? "payload解析失败" : $"room={request.Room} id={request.Id} target='{request.Target}' tail={request.Tail}",
            request.TotalLength, session);
    }
}

// op 24 UnknownOp24Req：上报玩家名+类别（组包 0x479327/0x4793dc）。
// payload E1(0/1) Str(玩家名)。调用点分布房间/对局/市场，常伴随其他动作包，
// 疑好友/屏蔽/举报类登记，无字符串证据，语义未知。
public sealed record UnknownOp24Request(int Type, string Name, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp24Request>
{
    public static UnknownOp24Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var type = -1;
        var name = "";
        try
        {
            type = AuditParse.ByteOrNeg(ref reader);
            name = AuditParse.StringOrEmpty(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp24Request(type, name, reader.Remaining, totalLength, true);
        }

        return new UnknownOp24Request(type, name, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp24Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp24Request>
{
    public void Handle(ClientSession session, UnknownOp24Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp24", 24, "上报玩家名(语义未知)",
            request.ParseFailed ? "payload解析失败" : $"type={request.Type} name='{request.Name}'",
            request.TotalLength, session);
    }
}

// op 48 GuildChatReq：聊天模式 2 的频道聊天，疑公会聊天（组包 0x4eb839）。
// payload E4(疑公会ID) E1(1) Str(文本)。模式 1 走 op 18 普通聊天、
// 模式 0 走 op 22 私聊。“公会”定性为高置信推测，E4 未直接钉死。
public sealed record GuildChatRequest(int GuildId, int Flag, int TextLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<GuildChatRequest>
{
    public static GuildChatRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var guildId = -1;
        var flag = -1;
        var textLength = -1;
        try
        {
            guildId = AuditParse.Int32OrNeg(ref reader);
            flag = AuditParse.ByteOrNeg(ref reader);
            textLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new GuildChatRequest(guildId, flag, textLength, reader.Remaining, totalLength, true);
        }

        return new GuildChatRequest(guildId, flag, textLength, reader.Remaining, totalLength, false);
    }
}

public sealed class GuildChatHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<GuildChatRequest>
{
    public void Handle(ClientSession session, GuildChatRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "GuildChat", 48, "疑公会聊天",
            request.ParseFailed ? "payload解析失败" : $"guildId={request.GuildId} flag={request.Flag} textLen={request.TextLength}",
            request.TotalLength, session);
    }
}

// op 72 SpeakerReq：喇叭道具多行喊话（组包 0x4DE0F9，与 S→C 72 用户列表无关）。
// payload E1(喇叭类型) E1(样式/颜色 0..5) E1(行数) 令牌串×行数 E1(尾标志，疑广场/大厅)。
// 客户端组包前已本地校验并扣减喇叭（每行 1 个，0x4DE161 起查 cat15 库存），
// 服务端仍须权威扣减并同步库存，否则重登数量恢复；广播走 S→C op 80 顶部轮播。
// 小喇叭物品 item_id=10008（cat15 Item/ItemSpeaker，商城单卖/6 个装）。
public sealed record SpeakerRequest(
    int Type,
    int Style,
    IReadOnlyList<string> Lines,
    int Tail,
    int RestLength,
    int TotalLength,
    bool ParseFailed) : IInboundPacket<SpeakerRequest>
{
    // 小喇叭物品 id（item_def cat15 唯一条目）。
    public const int SpeakerItemId = 10008;

    // 行数上限：客户端多行宏最多 3 行（SpeakerMulti00..22），留余量防畸形包。
    public const int MaxLines = 16;

    public static SpeakerRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var type = -1;
        var style = -1;
        var lines = new List<string>();
        var tail = -1;
        try
        {
            type = AuditParse.ByteOrNeg(ref reader);
            style = AuditParse.ByteOrNeg(ref reader);
            var count = AuditParse.ByteOrNeg(ref reader);
            if (count < 0 || count > MaxLines)
            {
                return new SpeakerRequest(
                    type, style, lines, tail, reader.Remaining, totalLength, true);
            }

            for (var i = 0; i < count; i++)
            {
                lines.Add(reader.ReadTokenString());
            }

            tail = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new SpeakerRequest(
                type, style, lines, tail, reader.Remaining, totalLength, true);
        }

        return new SpeakerRequest(
            type, style, lines, tail, reader.Remaining, totalLength, false);
    }
}

public sealed class SpeakerHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SpeakerRequest>
{
    public void Handle(ClientSession session, SpeakerRequest request)
    {
        var lines = request.Lines
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
        var profile = HandlerSupport.Player(game, session);
        if (request.ParseFailed || profile is null || lines.Length == 0)
        {
            AuditLog.Log(
                logger, "Speaker", 72, "喇叭喊话拒绝",
                $"parseFailed={request.ParseFailed} bound={profile is not null} lines={lines.Length}",
                request.TotalLength, session);
            return;
        }

        // 每行消耗 1 个小喇叭（与客户端本地扣减一致）；不足整单拒绝不误扣不广播。
        if (!game.Players.TryConsumeItem(
                profile.UserId, SpeakerRequest.SpeakerItemId, lines.Length, out var remaining))
        {
            AuditLog.Log(
                logger, "Speaker", 72, "喇叭数量不足拒绝",
                $"need={lines.Length} have={remaining}",
                request.TotalLength, session);
            session.Send(new ChatSystemNoticePacket("小喇叭数量不足"));
            return;
        }

        // 库存同步与进频道握手同序：op413 → op198 全量 → op413。
        var entries = UserInventoryPacket.EntriesOf(profile.Inventory);
        session.Send(
            new UserInventoryInfoPacket(),
            new UserInventoryPacket(Inventories: [entries, entries]),
            new UserInventoryInfoPacket());

        // 单频道下广播给全部已绑定在线玩家（含发送者，客户端不做本地回显）。
        // TODO 待逆向确认：类型字段是否区分小喇叭频道/大喇叭全服范围，现统一全服广播。
        var packet = new SpeakerBroadcastPacket(
            Style: Math.Clamp(request.Style, 0, 5),
            Lines: lines.Select(line => ChatLine.Format(profile.CharName, line)).ToArray());
        foreach (var target in game.ConnectedClients().Append(session).Distinct())
        {
            if (target.IsConnected)
            {
                target.Send(packet);
            }
        }

        AuditLog.Log(
            logger, "Speaker", 72, "喇叭喊话",
            $"type={request.Type} style={request.Style} lines={lines.Length} " +
            $"remaining={remaining} tail={request.Tail}",
            request.TotalLength, session);
    }
}

// op 93 ChangeRoomNameReq：修改房间名（斜杠命令 0x1b，组包 0x4f3644 等三处）。
// payload Str(新房名，截断 21 字符)。房名同步疑走 S→C 113，未钉死。置信度高。
public sealed record ChangeRoomNameRequest(string Name, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<ChangeRoomNameRequest>
{
    public static ChangeRoomNameRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var name = "";
        try
        {
            name = AuditParse.StringOrEmpty(ref reader);
        }
        catch (ProtocolException)
        {
            return new ChangeRoomNameRequest(name, reader.Remaining, totalLength, true);
        }

        return new ChangeRoomNameRequest(name, reader.Remaining, totalLength, false);
    }
}

public sealed class ChangeRoomNameHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ChangeRoomNameRequest>
{
    public void Handle(ClientSession session, ChangeRoomNameRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "ChangeRoomName", 93, "修改房间名",
            request.ParseFailed ? "payload解析失败" : $"name='{request.Name}'",
            request.TotalLength, session);
    }
}

// op 96 UnknownOp96Req：某种频道聊天，疑公会/队伍（组包 0x4eba3d）。
// payload Str(文本)。聊天目标名等于特定串且角色数==1 时走此包，
// 频道类型未钉死（候选 GuildChatReq 待验证，与 op 48 的分工不明）。
public sealed record UnknownOp96Request(int TextLength, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp96Request>
{
    public static UnknownOp96Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var textLength = -1;
        try
        {
            textLength = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp96Request(textLength, reader.Remaining, totalLength, true);
        }

        return new UnknownOp96Request(textLength, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp96Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp96Request>
{
    public void Handle(ClientSession session, UnknownOp96Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp96", 96, "频道聊天(类型未知)",
            request.ParseFailed ? "payload解析失败" : $"textLen={request.TextLength}",
            request.TotalLength, session);
    }
}
