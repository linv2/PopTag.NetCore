using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 144：吃掉地面障碍结果，包体 E1(SlotId) + E1(GridX) + E1(GridY)。
public sealed record EatObstacleResultPacket(int SlotId, int GridX, int GridY) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotId);
        writer.WriteByte(GridX);
        writer.WriteByte(GridY);
    }
}
