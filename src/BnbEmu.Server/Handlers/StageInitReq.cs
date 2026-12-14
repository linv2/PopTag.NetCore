using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 78：阶段就绪 / 任务配置请求，客户端切换至频道/大厅阶段（stage 11）时发出，空载荷。
// 进频道批次中各请求分别触发回包：op 302 → [310, 302]，op 310 → [254, 72]，
// op 78 → [Unk293, QuestConfigTable, UserSimpleInfoResult, SessionInfoResult,
//          MyPageInfo, ItemDef, UserMarketItemList, UserMarketMyItemList]。
public sealed record StageInitRequest : IInboundPacket<StageInitRequest>
{
    public static StageInitRequest Parse(ref PacketReader reader) => new();
}

public sealed class StageInitHandler(GameContext game, ILogger<StageInitHandler>? logger = null)
    : IPacketHandler<StageInitRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<StageInitHandler>.Instance;

    public void Handle(ClientSession session, StageInitRequest request)
    {
        // 客户端在 SetStage(11) 之后自动补发 op 78，说明已回到大厅：
        // 只解绑本连接的房间槽位，房间本身保留在大厅列表里。
        session.Stage = HandlerSupport.LobbyStage;
        Game.Room.LeaveToLobby(game, session);

        var player = HandlerSupport.Player(game, session) ?? game.Players.ActiveProfile;
        var sessionToken = SsdCodec.EncodeName(player.CharName);
        var bomber = player.Bomber;
        _logger.LogInformation(
            "[StageInitReq] op 60 物品定义表: bomber={Bomber} ({Model}), cat=3 模型同步",
            bomber, CharacterRules.BomberModelName(bomber));
        session.Send(
            new Unk293Packet(),
            new QuestConfigTablePacket(),
            new UserSimpleInfoResultPacket(),
            new SessionInfoResultPacket(UserId: player.UserId, Session: sessionToken),
            new MyPageInfoPacket(
                Session: sessionToken,
                Users: [new MyPageUser(SlotIndex: 0, UserId: player.UserId, Session: sessionToken)]),
            ItemDefPacket.FromDomain(bomber, session.IsChinaClient),
            new UserMarketItemListPacket(),
            new UserMarketMyItemListPacket());
    }
}
