using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 315：请求进入商城，payload = E1(tab/category，点商城默认 0)，客户端同时置等待锁。
// 服务端依次下发：op 259 EnterShopResult(success) 解锁 → op 17 EnterShopStage 切商城舞台
// → op 201 CashBalance 同步 NX Cash（由商城 stage 分派，故放在 op 17 之后）。
// 进商城前的舞台（大厅 11 / 房间 12）记入 ShopReturnStage：退出时客户端完全听服务端
// ChangeStage(stageId)，不记来源房间内进商城再返回会被硬拉回大厅。
public sealed record EnterShopRequest(int Tab) : IInboundPacket<EnterShopRequest>
{
    public static EnterShopRequest Parse(ref PacketReader reader) => new(reader.ReadByte());
}

public sealed class EnterShopHandler(GameContext game) : IPacketHandler<EnterShopRequest>
{
    public void Handle(ClientSession session, EnterShopRequest request)
    {
        if (session.Stage != HandlerSupport.ShopStage)
        {
            session.ShopReturnStage = session.Stage;
        }

        session.Stage = HandlerSupport.ShopStage;
        session.Send(
            new EnterShopResultPacket(Success: true),
            new EnterShopStagePacket(Lucci: game.Players.LucciOf(session)),
            new CashBalancePacket(Cash: game.Players.CashOf(session)));
    }
}
