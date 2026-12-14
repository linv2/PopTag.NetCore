using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S op 151：幽灵/局内槽位状态上报请求。
// 客户端在槽位状态变动时可能上报，服务端静默消费，避免找不到 Handler 警告。
public sealed record GenerateGhostRequest(int PayloadLength)
    : IInboundPacket<GenerateGhostRequest>
{
    public static GenerateGhostRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class GenerateGhostHandler(GameContext game) : IPacketHandler<GenerateGhostRequest>
{
    public void Handle(ClientSession session, GenerateGhostRequest request)
    {
        _ = game;
        _ = session;
        _ = request;
    }
}
