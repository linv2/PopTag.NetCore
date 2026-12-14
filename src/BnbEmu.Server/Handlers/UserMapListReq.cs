using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 310：本机玩家信息同步请求（opcode_recv.yaml 名 SelfUserInfoReq，空载荷）。
// 回应 op 254 是本机玩家自身信息（每个本机玩家一条），客户端用它画大厅左上等级面板
// （名牌/段位/等级/名字/经验环），随后跟发 op 72 在线用户列表。
public sealed record SelfUserInfoRequest : IInboundPacket<SelfUserInfoRequest>
{
    public static SelfUserInfoRequest Parse(ref PacketReader reader) => new();
}

public sealed class SelfUserInfoHandler(GameContext game) : IPacketHandler<SelfUserInfoRequest>
{
    public void Handle(ClientSession session, SelfUserInfoRequest request)
    {
        var player = HandlerSupport.Player(game, session) ?? game.Players.ActiveProfile;
        session.Send(
            new SelfUserInfoPacket(User: SelfUserInfoEntry.FromDomain(
                player,
                nameplate: AppearanceRules.NamePlateStyle(player),
                expPercent: AppearanceRules.ExpPercent(player))),
            SessionListPacket.FromDomain(
                game.ConnectedClients()
                    .Select(c => HandlerSupport.Player(game, c))
                    .OfType<PlayerProfile>()));
    }
}
