using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 15：频道状态轮询（server = CChannelCache::OnChannelsStateReq）。
// 客户端在频道列表界面周期性发送（约 1s 一次）；payload = [E2 序号/校验][E4 频道 hash][E4 频道 hash]
// （两个 hash 同值，与 op 7 OnConnEstablished 携带的双 hash 一致），服务端不解析、只回 op 13 ChannelsState
// 让客户端刷新频道列表（真实服务器的直接回应未被干净抓到，回状态块与语义吻合）。
public sealed record ChannelsStateRequest(int PayloadLength) : IInboundPacket<ChannelsStateRequest>
{
    public static ChannelsStateRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class ChannelsStateHandler(GameContext game) : IPacketHandler<ChannelsStateRequest>
{
    public void Handle(ClientSession session, ChannelsStateRequest request)
    {
        session.Send(ChannelsStatePacket.FromDomain(game.Config));
    }
}
