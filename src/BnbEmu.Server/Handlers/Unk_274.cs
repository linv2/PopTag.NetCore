using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 274：进频道握手批次，客户端在「进频道握手推送」收完后跟发 274(13B)×2 + 281(空) + 276(空)，
// 真实服务器无逐包回应（后续推送为服务器主动跟发，见 JoinSessionReq），空消费。
// TODO(未逆向): 原始名称与 13B 载荷语义未知，保留 Unk_274 占位名。
public sealed record Unk274Request(int PayloadLength) : IInboundPacket<Unk274Request>
{
    public static Unk274Request Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class Unk274Handler(GameContext game) : IPacketHandler<Unk274Request>
{
    public void Handle(ClientSession session, Unk274Request request)
    {
        _ = game;
    }
}
