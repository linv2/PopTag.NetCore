using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 0：会话连接（首连）打开请求，客户端连上游戏端口后发的第一个业务包。
// english 载荷 22B（opcode 后剩 20B = 5×Encode4，内容服务端不使用）；
// nation=china 载荷 30B（多两个 E4：config65 + multisvrn 时间戳，opcode 后剩 28B）。
// 真实服务器在同一连线上主动推送启动序列：193 | 2 FirstInfoInit | 67 | 1 MultiServerInit | 51；
// china 按序等 193→2→67→61→1→51（缺 op61 读到 op1 即判失败），且 op1 登录条目端口须为
// china 端口 3848、服务器组须下发 6 组（区服选择窗硬编码读 6 条）、包尾多一个 u8。
// china 判定：连入 3848 端口（TcpGameServer 置位）或 op0 载荷长度 >= 28。
// 缺少 op 1 MultiServerInit 客户端就拿不到登录服务器地址，报「无法连接登入服务器」。
public sealed record AskFirstSessionRequest(int PayloadLength) : IInboundPacket<AskFirstSessionRequest>
{
    // china 载荷 opcode 后剩余字节数下限（english 20 / china 28）。
    public const int ChinaPayloadMinLength = 28;

    public static AskFirstSessionRequest Parse(ref PacketReader reader) =>
        new(reader.Remaining);
}

public sealed class AskFirstSessionHandler(GameContext game) : IPacketHandler<AskFirstSessionRequest>
{
    public void Handle(ClientSession session, AskFirstSessionRequest request)
    {
        if (request.PayloadLength >= AskFirstSessionRequest.ChinaPayloadMinLength)
        {
            session.IsChinaClient = true;
        }

        if (session.IsChinaClient)
        {
            session.Send(
                new FirstSessionNotifyPacket(),
                new FirstInfoInitPacket(),
                new FirstInfoTailPacket(),
                new MultiServerNoticePacket(),
                MultiServerInitPacket.FromDomain(game.Config, china: true),
                new CurseFilterTablePacket());
        }
        else
        {
            session.Send(
                new FirstSessionNotifyPacket(),
                new FirstInfoInitPacket(),
                new FirstInfoTailPacket(),
                MultiServerInitPacket.FromDomain(game.Config),
                new CurseFilterTablePacket());
        }
    }

}
