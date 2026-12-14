using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 22：舞台消息气泡（屏幕中部提示，显示 10 秒；各舞台共用 vtable+228 实现 0x004FE33A）。
// 包体 E1(kind=0 自定义文本) + EncodeCipherStr(Message)；kind 1/3 为本地化键格式化、2 无参数，本包只用 0。
public sealed record StageNoticePacket(string Message) : OutboundPacket
{
    public override string ToString() => $"StageNoticePacket {{ Message = <{Message.Length}字> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0);
        writer.WriteCipherString(Message);
    }
}
