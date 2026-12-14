using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 281：进频道握手批次之一（81 → 274×2 → 281 → 276），空载荷空消费。
// TODO(未逆向): 原始名称与语义未知，保留 Unk_281 占位名。
public sealed record Unk281Request : IInboundPacket<Unk281Request>
{
    public static Unk281Request Parse(ref PacketReader reader) => new();
}

public sealed class Unk281Handler(GameContext game) : IPacketHandler<Unk281Request>
{
    public void Handle(ClientSession session, Unk281Request request)
    {
        _ = game;
    }
}
