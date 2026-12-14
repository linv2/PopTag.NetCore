using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 聊天行格式化与系统消息哨兵。
public static class ChatLine
{
    // 特殊发送者名：触发客户端 sub_4ED834 的系统消息分支（首串 "//" 后再读一串作无前缀公告）。
    public const string SystemChatSender = "//";

    // 格式化为「角色名 : 内容」：客户端按 " : " 解析说话者与正文（高亮、最近密聊、头顶气泡）。
    public static string Format(string senderName, string text)
    {
        var safeName = senderName.Trim();
        if (safeName.Length == 0)
        {
            safeName = "Player";
        }

        return $"{safeName} : {text}";
    }
}

// S→C op 21：普通全体聊天/系统消息（大厅/房间/对局通用，客户端 sub_4ED834）。
// 普通：EncodeCipherStr("名 : 内容") + Encode1(Highlight)；
// 系统（SenderName="//"）：EncodeCipherStr("//") + EncodeCipherStr(Text) + Encode1(Highlight)。
public sealed record ChatMessagePacket(string SenderName, string Text, bool Highlight = false) : OutboundPacket
{
    // 聊天内容脱敏。
    public override string ToString() =>
        $"ChatMessagePacket {{ SenderName = {SenderName}, Text = <{Text.Length}字>, Highlight = {Highlight} }}";

    public override void Write(ref PacketWriter writer)
    {
        if (SenderName == ChatLine.SystemChatSender)
        {
            writer.WriteCipherString(ChatLine.SystemChatSender);
            writer.WriteCipherString(Text);
        }
        else
        {
            writer.WriteCipherString(ChatLine.Format(SenderName, Text));
        }

        writer.WriteByte(Highlight ? 1 : 0);
    }
}

// S→C op 26：聊天框纯系统提示（CChatStage sub_4EAD8E）。
// Kind：0 原文直出、1 按 CsysStr 本地化键查表、2 按另一本地化表、3 读额外参数格式化（本包不带参数）。
public sealed record ChatSystemNoticePacket(string Text, int Kind = 0) : OutboundPacket
{
    public override string ToString() =>
        $"ChatSystemNoticePacket {{ Text = <{Text.Length}字>, Kind = {Kind} }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteCipherString(Text);
        writer.WriteByte(Kind);
    }
}

// S→C op 23：队伍/定向聊天（对局气泡 sub_4E3AE6；与 op 21 不同，包体只有字符串、无颜色字节）。
public sealed record TeamChatMessagePacket(string SenderName, string Text) : OutboundPacket
{
    public override string ToString() =>
        $"TeamChatMessagePacket {{ SenderName = {SenderName}, Text = <{Text.Length}字> }}";

    public override void Write(ref PacketWriter writer) =>
        writer.WriteCipherString(ChatLine.Format(SenderName, Text));
}

// 注：op 30 SystemMsg（事件列表公告）原版仅在 opcode_send.yaml 占位、无实现函数，
// 本移植不虚构实体，注册覆盖报告中列明。
