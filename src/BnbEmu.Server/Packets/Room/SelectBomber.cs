using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 109：选择角色回显，包体 E1(Data)。
public sealed record SelectBomberPacket(int Data) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(Data);
}
