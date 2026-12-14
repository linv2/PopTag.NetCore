using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 147：用有些道具会发（像飞镖），服务端静默消费（原版空 handler）。
public sealed record SetEffectRequest(int PayloadLength) : IInboundPacket<SetEffectRequest>
{
    public static SetEffectRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class SetEffectHandler(GameContext game) : IPacketHandler<SetEffectRequest>
{
    public void Handle(ClientSession session, SetEffectRequest request)
    {
        _ = game;
        _ = session;
        _ = request;
    }
}
