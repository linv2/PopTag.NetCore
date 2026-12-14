using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 61：multisvrn.ssd 通知块（china 首连握手期望，处理 0x6BC6EF：读 u8，非 0 再读 SSD 块，
// 0 表示无新块用缓存）。english 首推不发此包。最小形态 Encode1(0) 待真机验证（TODO）。
public sealed record MultiServerNoticePacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(0);
}
