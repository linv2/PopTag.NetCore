using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// S→C op 89：开启练习模式房间回应（CGameSessionTable::DoCreatePracticeSession）。
// 包体 E1(0) + E2(0) + E4(2)，与原版常数一致。
public sealed record CreatePracticeSessionResultPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0);
        writer.WriteUInt16(0);
        writer.WriteInt32(2);
    }
}
