using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 39：永远紧跟在 RegisterSessionKey(op 297) 之后发送，payload 仅 [E1(0)]，
// 抓包均无回应，属进频道的附属通知，空消费。
// TODO(未逆向): 原始名称与语义未知，保留 Unk_39 占位名。
public sealed record Unk39Request(int Value) : IInboundPacket<Unk39Request>
{
    public static Unk39Request Parse(ref PacketReader reader) => new(reader.ReadByte());
}

public sealed class Unk39Handler(GameContext game) : IPacketHandler<Unk39Request>
{
    public void Handle(ClientSession session, Unk39Request request)
    {
        _ = game;
    }
}
