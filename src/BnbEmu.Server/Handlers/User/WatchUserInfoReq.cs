using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 74：查看用户状态通知，包体 = E1(slotIndex) + E1(mode)。
// 个人名片对话框析构时发 (0,0) 结束查看自身资料；查看他人时发 (slotIndex,1) 开始查看。
// 服务端只消费不回包。
public sealed record WatchUserInfoRequest(int SlotIndex, int Mode) : IInboundPacket<WatchUserInfoRequest>
{
    public static WatchUserInfoRequest Parse(ref PacketReader reader)
    {
        var slotIndex = reader.ReadByte();
        var mode = reader.ReadByte();
        return new WatchUserInfoRequest(slotIndex, mode);
    }
}

public sealed class WatchUserInfoHandler(GameContext game) : IPacketHandler<WatchUserInfoRequest>
{
    public void Handle(ClientSession session, WatchUserInfoRequest request)
    {
        _ = game;
    }
}
