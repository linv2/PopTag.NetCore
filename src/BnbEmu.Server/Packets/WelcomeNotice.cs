using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 423：广告/公告横幅文案（大厅与房间顶部滚动；抓包基准文案 "Welcome to PopTag!"，
// 默认已改自定义文案）。包体 = EncodeCipherStr(Text) + Encode4(DisplayMs)；
// DisplayMs 抓包恒 35000，推测显示时长/轮播间隔，语义未实测（TODO），改动偏离抓包基准。
public sealed record WelcomeNoticePacket(string Text = "欢迎来到泡泡堂！", int DisplayMs = 35000) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteCipherString(Text);
        writer.WriteInt32(DisplayMs);
    }
}
