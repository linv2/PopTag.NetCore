using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 302：玩家舞台/特性状态同步请求。客户端进入舞台（大厅/房间/广场）及个人主页、
// 道具变更时发送，载荷为 E1(flag，通常为 0)；服务端回复个人市场/状态列表
// （S→C op 310 与 op 302 握手批次）。
public sealed record UserStageSyncRequest(int Flag) : IInboundPacket<UserStageSyncRequest>
{
    public static UserStageSyncRequest Parse(ref PacketReader reader) => new(reader.ReadByte());
}

public sealed class UserStageSyncHandler(GameContext game) : IPacketHandler<UserStageSyncRequest>
{
    public void Handle(ClientSession session, UserStageSyncRequest request)
    {
        _ = game;
        session.Send(new UserMarketItemListPacket(), new UserMarketMyItemListPacket());
    }
}
