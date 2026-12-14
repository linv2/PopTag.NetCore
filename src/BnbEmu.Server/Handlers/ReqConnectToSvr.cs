using BnbEmu.Server.Configuration;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 6：选择频道后取进频道连线地址（server = CLoginPool::OnReqConnectToSvr）。
// 请求 = E1(channelId) + E4(idx，同一频道号在频道列表内的子序号，须原样回显)；
// 必须回 S→C op 7 ResConnectToSvr（回 op 6 客户端会忽略、频道点击无反应），
// 进频道新连接端口须与客户端类型一致（china 3848 banner Ver=63 / english 3838）。
public sealed record ReqConnectToSvrRequest(int ChannelId, int Index) : IInboundPacket<ReqConnectToSvrRequest>
{
    public static ReqConnectToSvrRequest Parse(ref PacketReader reader)
    {
        var channelId = reader.ReadByte();
        var index = reader.ReadInt32();
        return new ReqConnectToSvrRequest(channelId, index);
    }
}

public sealed class ReqConnectToSvrHandler(GameContext game) : IPacketHandler<ReqConnectToSvrRequest>
{
    public void Handle(ClientSession session, ReqConnectToSvrRequest request)
    {
        session.Send(new ResConnectToSvrPacket(
            Success: true,
            ChannelId: request.ChannelId,
            Idx: request.Index,
            ServerIp: game.Config.Network.ServerIp,
            Port: session.IsChinaClient ? ServerConstants.ChinaTcpPort : ServerConstants.EnglishTcpPort));
    }
}
