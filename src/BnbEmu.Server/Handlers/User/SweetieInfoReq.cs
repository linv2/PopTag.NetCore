using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 288：情侣/伴侣信息查询请求。打开其他玩家名片时客户端发送令牌串(伴侣名)，
// 无伴侣时发 Encode2(0)。当前伴侣系统尚未启用，先空消费；
// 后续可下发伴侣情侣戒指与纪念日等信息。
public sealed record SweetieInfoRequest(string SweetieName) : IInboundPacket<SweetieInfoRequest>
{
    public static SweetieInfoRequest Parse(ref PacketReader reader) => new(reader.ReadTokenString());
}

public sealed class SweetieInfoHandler(GameContext game) : IPacketHandler<SweetieInfoRequest>
{
    public void Handle(ClientSession session, SweetieInfoRequest request)
    {
        _ = game;
    }
}
