using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 64：进频道后客户端批次请求之一，载荷 = E2(0)；
// 回应（13B 版 op 4）由 StageInitReq(op 78) 链按线序发出，本 handler 只消费不回包。
public sealed record UserSimpleInfoRequest(int Value) : IInboundPacket<UserSimpleInfoRequest>
{
    public static UserSimpleInfoRequest Parse(ref PacketReader reader) => new(reader.ReadUInt16());
}

public sealed class UserSimpleInfoHandler(GameContext game) : IPacketHandler<UserSimpleInfoRequest>
{
    public void Handle(ClientSession session, UserSimpleInfoRequest request)
    {
        _ = game;
    }
}
