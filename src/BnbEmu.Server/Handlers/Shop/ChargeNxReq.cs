using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 277：商城「Charge NX」充值点券请求，空包无 payload，客户端无等待锁、不期待回应。
// 模拟器复用该按钮：每次请求同时给玩家加点券与金币，并下发
// S→C op 201 CashBalance 与 op 122 UserDynamicInfoValue 同步余额。
public sealed record ChargeNxRequest : IInboundPacket<ChargeNxRequest>
{
    public static ChargeNxRequest Parse(ref PacketReader reader) => new();
}

public sealed class ChargeNxHandler(GameContext game) : IPacketHandler<ChargeNxRequest>
{
    public const int ChargeNxAmount = 10_000;
    public const int ChargeLucciAmount = 1_000_000;

    public void Handle(ClientSession session, ChargeNxRequest request)
    {
        var userId = session.PlayerId ?? game.Players.ActiveProfile.UserId;
        session.Send(
            new CashBalancePacket(Cash: game.Players.ChargeCash(userId, ChargeNxAmount)),
            new UserDynamicInfoValuePacket(
                Key: 0, Value: game.Players.ChargeLucci(userId, ChargeLucciAmount)));
    }
}
