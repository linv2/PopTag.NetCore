using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// S→C op 74：用户位置/状态查询回应（答 C→S op 68）。
// E1(Found)，未找到只弹框到此结束；找到跟普通串 Name + E1(PresenceState 同 op 73 编码)
// + E4(UserId 读后丢弃) + 令牌串 ChannelName + E2(RoomIndex 0xFFFF 等待室)
// + 令牌串 RoomName + E1(0)。字符串普通/令牌区别按处理函数读法，真机显示待验（TODO）。
public sealed record UserLocationResultPacket(
    bool Found,
    string Name = "",
    int PresenceState = Presence.NotLoggedIn,
    int UserId = 0,
    string ChannelName = "",
    int RoomIndex = Presence.NoRoom,
    string RoomName = "") : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Found ? 1 : 0);
        if (!Found)
        {
            return;
        }

        writer.WriteString(Name);
        writer.WriteByte(PresenceState);
        writer.WriteInt32(UserId);
        writer.WriteCipherString(ChannelName);
        writer.WriteUInt16(RoomIndex);
        writer.WriteCipherString(RoomName);
        writer.WriteByte(0);
    }
}
