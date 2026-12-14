using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 15：进入大厅舞台（CChannelPool::OnAddNewSocket / OnEnterLobbyStage）。原版为空包体。
public sealed record EnterLobbyStagePacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
    }
}
