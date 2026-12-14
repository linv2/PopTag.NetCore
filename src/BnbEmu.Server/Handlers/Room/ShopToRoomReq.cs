using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 80：客户端「切回房间舞台」时的会话回报，body = E2(sessionShort) + E4(sessionId)，
// 字段宽容读取。唯一发送条件是商城舞台收到 S→C op 97 且 stageId 为房间舞台；发完立即切舞台，
// 没有等待锁，客户端不等回应。服务端同步舞台状态、重放房间链（init=false），
// 再按权威角色补发 op 20 把角色写回客户端 CUDI（修复「进商城返回后角色变宝宝」：
// 房间链只重设槽位 UI、从不写 CUserDynamicInfo，op 20 第 8 栏同时带 Lucci）。
public sealed record ShopToRoomRequest(int SessionShort, int SessionId) : IInboundPacket<ShopToRoomRequest>
{
    public static ShopToRoomRequest Parse(ref PacketReader reader)
    {
        var sessionShort = reader.Remaining >= 2 ? reader.ReadUInt16() : 0;
        var sessionId = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
        return new ShopToRoomRequest(sessionShort, sessionId);
    }
}

public sealed class ShopToRoomHandler(GameContext game, ILogger<ShopToRoomHandler>? logger = null)
    : IPacketHandler<ShopToRoomRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ShopToRoomHandler>.Instance;

    public void Handle(ClientSession session, ShopToRoomRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        var bomber = player?.Bomber ?? 0;

        session.Stage = HandlerSupport.IsRoomStage(session.ShopReturnStage)
            ? session.ShopReturnStage
            : HandlerSupport.RoomStage;
        _logger.LogInformation(
            "[ShopToRoomReq] op80 客户端已切回房间舞台 stage={Stage} | sessionShort={SessionShort} sessionId={SessionId}",
            session.Stage, request.SessionShort, request.SessionId);

        var room = HandlerSupport.RoomOf(session);
        if (room is not null)
        {
            RoomEntryChain.SendRoomEntryChain(session, room, init: false);
        }
        else
        {
            _logger.LogWarning("[ShopToRoomReq] op80 切回房间舞台时 room 为空，跳过补推房间链");
        }

        session.Send(new UserDynamicInfoPacket(
            Bomber: bomber,
            Level: player?.Level ?? PlayerProfile.DefaultLevel,
            Lucci: game.Players.LucciOf(session),
            Win: player?.Win ?? 0,
            Lose: player?.Lose ?? 0,
            Draw: player?.Draw ?? 0));
    }
}
