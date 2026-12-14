using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 105 单槽角色变体：房间内切换角色回显（答 C→S op 87，清等待锁 5）。
// 包体 E1(Slot)+E1(Bomber)；与 SetPlayer/PracticeSetPlayer 同 opcode 但体不同。
public sealed record SlotBomberPacket(int Slot, int Bomber) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Slot);
        writer.WriteByte(Bomber);
    }
}
