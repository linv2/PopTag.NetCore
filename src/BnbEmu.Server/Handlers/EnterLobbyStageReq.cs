using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 83：进大厅舞台请求（CChannelPool::OnEnterLobbyStage），空载荷，回 EnterLobbyStage。
public sealed record EnterLobbyStageRequest : IInboundPacket<EnterLobbyStageRequest>
{
    public static EnterLobbyStageRequest Parse(ref PacketReader reader) => new();
}

public sealed class EnterLobbyStageHandler(GameContext game) : IPacketHandler<EnterLobbyStageRequest>
{
    public void Handle(ClientSession session, EnterLobbyStageRequest request)
    {
        _ = game;
        session.Send(new EnterLobbyStagePacket());
    }
}
