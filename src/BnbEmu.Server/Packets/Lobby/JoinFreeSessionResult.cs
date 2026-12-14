using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// S→C op 84：快速加入房间结果（答 C→S op 77）。成功 E1(0)+E2(房号)+E4(序号)+E1(房型)+E1(状态)；
// 失败 2..12 只弹框不再读字段（无 case 1），失败包仅 1 字节。默认 2=找不到空房间。
public sealed record JoinFreeSessionResultPacket(
    int Result = 2,
    int Session = 0,
    int Seq = 0,
    int SessionType = 0,
    int State = 0) : OutboundPacket
{
    public const int NoRoom = 2;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Result);
        if (Result == 0)
        {
            writer.WriteUInt16(Session);
            writer.WriteInt32(Seq);
            writer.WriteByte(SessionType);
            writer.WriteByte(State);
        }
    }
}
