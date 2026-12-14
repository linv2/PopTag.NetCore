using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 108：选图回应（CPrepareStage case 108，解选图等待锁刷新地图 UI）。
// 包体 E2(Result) + E2(ThemeId) + E4(MapId)。
public sealed record SelectMapPacket(int MapId, int Result = 0, int ThemeId = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Result);
        writer.WriteUInt16(ThemeId);
        writer.WriteInt32(MapId);
    }
}
