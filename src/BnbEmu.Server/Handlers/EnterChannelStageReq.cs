using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 9：旧 TW 表的进频道舞台请求（server = RequestEnterChannelStage），EN 真实流程走 op 11。
// 载荷为频道缓存 hash（Encode4），服务端不校验，依次回频道信息/状态/游戏状态/扩展信息四包。
public sealed record EnterChannelStageRequest(int ChannelCacheHash) : IInboundPacket<EnterChannelStageRequest>
{
    public static EnterChannelStageRequest Parse(ref PacketReader reader) => new(reader.ReadInt32());
}

public sealed class EnterChannelStageHandler(GameContext game) : IPacketHandler<EnterChannelStageRequest>
{
    public void Handle(ClientSession session, EnterChannelStageRequest request)
    {
        session.Send(
            new ChannelsInfoPacket(),
            ChannelsStatePacket.FromDomain(game.Config),
            new ChannelsGameStatePacket(),
            ChannelsExtraInfoPacket.FromDomain(game.Config));
    }
}
