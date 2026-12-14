using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 301：打开个人中心阶段通知，空包。服务端空消费即可
// （名片弹窗由 op 66 UserRestrictReq 的 isMe 分支下发 op 73 唤醒）。
public sealed record MyPageRequest : IInboundPacket<MyPageRequest>
{
    public static MyPageRequest Parse(ref PacketReader reader) => new();
}

public sealed class MyPageHandler(GameContext game) : IPacketHandler<MyPageRequest>
{
    public void Handle(ClientSession session, MyPageRequest request)
    {
        _ = game;
    }
}
