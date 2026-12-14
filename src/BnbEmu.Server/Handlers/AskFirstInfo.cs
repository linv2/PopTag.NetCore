using BnbEmu.Server.Codec;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 2：登录连接凭据上报（server = CLoginPool::OnAskFirstInfo）。
// 包体 = Encode4 + 36B passport 票据，模拟器不验证票据；回应 op 4 AskFirstInfoResult(65B)。
// 真实服务器不回 FirstInfoInit（1861B 是首连上的主动推送，见 AskFirstSession）。
public sealed record AskFirstInfoRequest(int Reserved, byte[] Ticket) : IInboundPacket<AskFirstInfoRequest>
{
    public static AskFirstInfoRequest Parse(ref PacketReader reader)
    {
        var reserved = reader.ReadInt32();
        var ticket = reader.ReadRawBytes(reader.Remaining);
        return new AskFirstInfoRequest(reserved, ticket);
    }

    // 票据是敏感字段，日志/调试输出一律脱敏。
    public override string ToString() => $"AskFirstInfoRequest {{ Reserved = {Reserved}, Ticket = <{Ticket.Length}B> }}";
}

public sealed class AskFirstInfoHandler(GameContext game) : IPacketHandler<AskFirstInfoRequest>
{
    public void Handle(ClientSession session, AskFirstInfoRequest request)
    {
        var profile = HandlerSupport.Player(game, session) ?? game.Players.ActiveProfile;
        session.Send(new AskFirstInfoResultPacket(
            UserId: profile.UserId,
            Session: SsdCodec.EncodeName(profile.CharName)));
    }
}
