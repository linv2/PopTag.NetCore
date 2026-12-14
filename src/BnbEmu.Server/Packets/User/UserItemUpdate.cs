using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// S→C op 274：持有/装备道具槽位更新（进频道握手连发两条）。
// E1(SlotType 玩家槽) + E4(ItemId 角色卡 id) + E4(Quantity) + E4(ExpireHours) + E1(Flag1) + E1(Flag2)。
public sealed record UserItemUpdatePacket(
    int SlotType = 0,
    int ItemId = 1,
    int Quantity = 0,
    int ExpireHours = 0,
    int Flag1 = 7,
    int Flag2 = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(SlotType);
        writer.WriteInt32(ItemId);
        writer.WriteInt32(Quantity);
        writer.WriteInt32(ExpireHours);
        writer.WriteByte(Flag1);
        writer.WriteByte(Flag2);
    }
}
