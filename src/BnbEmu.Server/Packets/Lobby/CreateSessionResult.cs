using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// S→C op 80：开房间回应（CGameSessionTable::CreateSession）。
// 包体 E1(0 结果) + E2(0 房间号) + E4(0) + E1(Mode)。
public sealed record CreateSessionResultPacket(int Mode) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0);
        writer.WriteUInt16(0);
        writer.WriteInt32(0);
        writer.WriteByte(Mode);
    }
}
