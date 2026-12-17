using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 80：喇叭顶部广播（CChatStage 分发 0x4EECFA → 解码 0x4E68F6）。
// 包体 E1(样式) + E1(行数) + 行数×EncodeCipherStr(文本)，客户端写入 3 槽轮播队列。
// 文本按「角色名 : 内容」下发，客户端据冒号解析发送者。
// TODO 待逆向确认：首字节与请求 op72 的类型/样式两字段的对应关系，现回填样式（颜色 0..5）。
public sealed record SpeakerBroadcastPacket(int Style, IReadOnlyList<string> Lines) : OutboundPacket
{
    public IReadOnlyList<string> Lines { get; init; } = Lines.ToArray();

    // 喊话内容脱敏。
    public override string ToString() =>
        $"SpeakerBroadcastPacket {{ Style = {Style}, Lines = {Lines.Count}行 }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Style);
        writer.WriteByte(Lines.Count);
        foreach (var line in Lines)
        {
            writer.WriteCipherString(line);
        }
    }
}
