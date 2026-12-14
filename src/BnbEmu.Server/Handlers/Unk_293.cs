using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 293：进频道后客户端批次请求之一，空载荷；
// 回应由 StageInitReq(op 78) 链按线序发出，本 handler 空消费。
// TODO(未逆向): 原始名称与语义未知，保留 Unk_293 占位名。
public sealed record Unk293Request : IInboundPacket<Unk293Request>
{
    public static Unk293Request Parse(ref PacketReader reader) => new();
}

public sealed class Unk293Handler(GameContext game) : IPacketHandler<Unk293Request>
{
    public void Handle(ClientSession session, Unk293Request request)
    {
        _ = game;
    }
}
