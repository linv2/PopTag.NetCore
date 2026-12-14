using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 267：商城购买请求。payload = E4(prodId，op 65 目录里的商品号) + E4(arg，数量/参数)
// + E1(flag，特性 16 开启时追加）；arg/flag 宽容读取，包体不足 4B 直接忽略。
// 发完客户端把等待锁置 1，必须收到 S→C op 202 BuyItemResult 才解除。
// 流程：查商品 → 校验余额与持有/堆叠上限 → 扣 Lucci/NX Cash → 入包 →
// 回 op 202 → 同步 Lucci(op 122) 与 Cash(op 201，仅 Cash 商品)。
public sealed record BuyItemRequest(int? ProdId, int Arg, int Flag) : IInboundPacket<BuyItemRequest>
{
    public static BuyItemRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < 4)
        {
            return new BuyItemRequest(null, 0, 0);
        }

        var prodId = reader.ReadInt32();
        var arg = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
        var flag = reader.Remaining >= 1 ? reader.ReadByte() : 0;
        return new BuyItemRequest(prodId, arg, flag);
    }
}

public sealed class BuyItemHandler(GameContext game, ILogger<BuyItemHandler>? logger = null)
    : IPacketHandler<BuyItemRequest>
{
    // S→C op 202 结果码（原 BUY_RESULT_*）：0 成功 / 1 错误 / 33 已拥有。
    private const int BuyResultSuccess = 0;
    private const int BuyResultError = 1;
    private const int BuyResultAlreadyHave = 33;

    private readonly ILogger _logger = logger ?? NullLogger<BuyItemHandler>.Instance;

    public void Handle(ClientSession session, BuyItemRequest request)
    {
        if (request.ProdId is null)
        {
            return;
        }

        var entry = ShopCatalogData.FindByProdId(request.ProdId.Value);
        _logger.LogInformation(
            "[BuyItemReq] prodId={ProdId} arg={Arg} flag={Flag} -> {Entry}",
            request.ProdId, request.Arg, request.Flag,
            entry is null
                ? "目录里没找到该 prodId"
                : $"itemId={entry.ItemId} cat={entry.Category} name='{entry.Name}' count={entry.Count} " +
                  $"price={entry.Price} currency={entry.Currency}");

        var player = HandlerSupport.Player(game, session);
        if (player is null || entry is null)
        {
            session.Send(
                new BuyItemResultPacket(Type: BuyResultError),
                new UserDynamicInfoValuePacket(Key: 0, Value: game.Players.LucciOf(session)));
            return;
        }

        var result = game.Players.PurchaseCatalogItem(player.UserId, entry);
        if (!result.Success)
        {
            var errCode = result.Status == PurchaseStatus.AlreadyOwned
                ? BuyResultAlreadyHave
                : BuyResultError;
            _logger.LogWarning(
                "[BuyItemReq] 购买失败: status={Status} errCode={ErrCode} lucci={Lucci} cash={Cash}",
                result.Status, errCode, result.Lucci, result.Cash);
            session.Send(
                new BuyItemResultPacket(Type: errCode),
                new UserDynamicInfoValuePacket(Key: 0, Value: result.Lucci));
            if (entry.Currency == ShopCurrency.Cash)
            {
                session.Send(new CashBalancePacket(Cash: result.Cash));
            }

            return;
        }

        session.Send(new BuyItemResultPacket(Type: BuyResultSuccess, Expire: 0L));
        _logger.LogInformation(
            "[BuyItemReq] 购买成功: itemId={ItemId} newCount={ItemCount} lucci={Lucci} cash={Cash}, 当前背包={Bag}",
            entry.ItemId, result.ItemCount, result.Lucci, result.Cash,
            player.Items.Select(i => $"{i.ItemId}x{i.Count}"));
        session.Send(new UserDynamicInfoValuePacket(Key: 0, Value: result.Lucci));
        if (entry.Currency == ShopCurrency.Cash)
        {
            session.Send(new CashBalancePacket(Cash: result.Cash));
        }
    }
}
