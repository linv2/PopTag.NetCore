using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// S→C op 122：本机玩家动态属性单值同步（CUserDynamicInfo::Set 端点，与 op 20 同 setter 同钳制）。
// 包体 E1(Key)+E4(Value)；Key 是本机玩家槽 0/1 不是货币种类，Value 为该槽 Lucci。
public sealed record UserDynamicInfoValuePacket(
    int Key = 0,
    int Value = PlayerProfile.DefaultLucci) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Key);
        writer.WriteInt32(Value);
    }
}
