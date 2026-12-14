using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;

namespace BnbEmu.Server.Handlers;

// 用户市场段 op 319-330（REA 定性 2026-12-11，市场最小可用 2026-12-12）：
// 319/324/325/328 列表、326 上架、327 下架、329 购买、330 改价为实作；
// 320/321/322/323 语义未钉死，DEBUG 审计消费（见 AuditHandlerSupport）。
// 字段未钉死处见 MarketService 注释，待真机样本对。
internal static class MarketHandlerSupport
{
    // 上架记录 → 市场列表条目：duration 填剩余秒数，status 暂放 listingId（待真机确认）。
    public static MarketItemEntry ToEntry(MarketListing listing)
    {
        var remainSec = Math.Max(
            (listing.ExpireAtMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000, 0);
        return new MarketItemEntry(
            (uint)listing.ItemId,
            (uint)listing.Price,
            listing.SellerName,
            (uint)remainSec,
            (ushort)listing.Id);
    }

    // 下发市场列表 + 我的寄售列表（空列表用一条全 0 空条目占位，与抓包一致）；
    // 同时记住本次列表供 op329 按下标定位。
    public static void SendMarketLists(GameContext game, ClientSession session, string? keyword = null)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            return;
        }

        var list = game.Market.ActiveListings(keyword);
        game.Market.RememberList(profile.UserId, list);
        session.Send(new UserMarketItemListPacket(
            list.Count > 0 ? list.Select(ToEntry).ToArray() : [MarketItemEntry.Empty]));
        var mine = game.Market.MyListings(profile.UserId);
        session.Send(new UserMarketMyItemListPacket(
            mine.Count > 0 ? mine.Select(ToEntry).ToArray() : [MarketItemEntry.Empty]));
    }

    // 下发 Lucci / Cash 余额同步（op305/op306，疑似待真机确认）。
    public static void SendBalance(GameContext game, ClientSession session)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            return;
        }

        session.Send(new UserMarketLucciSyncPacket(profile.Lucci));
        session.Send(new UserMarketCashSyncPacket(profile.Cash));
    }
}

// op 319 UnknownOp319Req：用户市场对象状态0时发送,疑市场进入/刷新（组包 0x62f63a）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：两E1及语义未钉死。
public sealed record UnknownOp319Request(int Unknown0, int Unknown1, int RestLength)
    : IInboundPacket<UnknownOp319Request>
{
    public static UnknownOp319Request Parse(ref PacketReader reader)
    {
        var unknown0 = AuditParse.ByteOrNeg(ref reader);
        var unknown1 = AuditParse.ByteOrNeg(ref reader);
        return new UnknownOp319Request(unknown0, unknown1, reader.Remaining);
    }
}

public sealed class UnknownOp319Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp319Request>
{
    public void Handle(ClientSession session, UnknownOp319Request request)
    {
        logger?.LogInformation(
            "[Market] 进入市场 op319 f0={Unknown0} f1={Unknown1} playerId={PlayerId}",
            request.Unknown0, request.Unknown1, session.PlayerId);
        MarketHandlerSupport.SendMarketLists(game, session);
        MarketHandlerSupport.SendBalance(game, session);
    }
}

// op 320 UnknownOp320Req：S→C op348确认对话框后回发两字符串（组包 0x4eeb50）。
// payload 前缀 S S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：两Str来源/含义未钉死。
public sealed record UnknownOp320Request(int String0Length, int String1Length, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp320Request>
{
    public static UnknownOp320Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var string0Length = -1;
        var string1Length = -1;
        try
        {
            string0Length = AuditParse.StringLengthOrNeg(ref reader);
            string1Length = AuditParse.StringLengthOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp320Request(string0Length, string1Length, reader.Remaining, totalLength, true);
        }

        return new UnknownOp320Request(string0Length, string1Length, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp320Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp320Request>
{
    public void Handle(ClientSession session, UnknownOp320Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp320", 320, "S→C op348确认对话框后回发两字符串",
            request.ParseFailed ? "payload解析失败" : $"s0Len={request.String0Length} s1Len={request.String1Length} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 321 UnknownOp321Req：全局对象字段非零时发送,常跟随op314（组包 0x676e25）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：未知。等待锁：未知。未钉死点：E4含义与功能区未钉死。
public sealed record UnknownOp321Request(int Unknown0, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp321Request>
{
    public static UnknownOp321Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        try
        {
            unknown0 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp321Request(unknown0, reader.Remaining, totalLength, true);
        }

        return new UnknownOp321Request(unknown0, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp321Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp321Request>
{
    public void Handle(ClientSession session, UnknownOp321Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp321", 321, "全局对象字段非零时发送,常跟随op314",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 322 UnknownOp322Req：使用某类物品后延迟1s发送,疑开箱/宝物后续请求（组包 0x654888）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：物品类型对应物、字段含义未钉死。
public sealed record UnknownOp322Request(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<UnknownOp322Request>
{
    public static UnknownOp322Request Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.Int32OrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new UnknownOp322Request(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new UnknownOp322Request(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class UnknownOp322Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp322Request>
{
    public void Handle(ClientSession session, UnknownOp322Request request)
    {
        _ = game;
        AuditLog.Log(
            logger, "UnknownOp322", 322, "使用某类物品后延迟1s发送,疑开箱/宝物后续请求",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 323 TournamentShopReq：锦标赛商店相关路径发送,疑进入/使用（组包 0x4fc85f）。
// payload 前缀 E1 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：两E1含义未钉死。
public sealed record TournamentShopRequest(int Unknown0, int Unknown1, int RestLength, int TotalLength, bool ParseFailed) : IInboundPacket<TournamentShopRequest>
{
    public static TournamentShopRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        var unknown0 = -1;
        var unknown1 = -1;
        try
        {
            unknown0 = AuditParse.ByteOrNeg(ref reader);
            unknown1 = AuditParse.ByteOrNeg(ref reader);
        }
        catch (ProtocolException)
        {
            return new TournamentShopRequest(unknown0, unknown1, reader.Remaining, totalLength, true);
        }

        return new TournamentShopRequest(unknown0, unknown1, reader.Remaining, totalLength, false);
    }
}

public sealed class TournamentShopHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<TournamentShopRequest>
{
    public void Handle(ClientSession session, TournamentShopRequest request)
    {
        _ = game;
        AuditLog.Log(
            logger, "TournamentShop", 323, "锦标赛商店相关路径发送,疑进入/使用",
            request.ParseFailed ? "payload解析失败" : $"f0={request.Unknown0} f1={request.Unknown1} rest={request.RestLength}",
            request.TotalLength, session);
    }
}

// op 324 UnknownOp324Req：与op319同一市场对象标志非零时发送,疑离开/刷新（组包 0x62f4e1）。
// payload 前缀 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：E1含义与语义未钉死。
public sealed record UnknownOp324Request(int Unknown0, int RestLength)
    : IInboundPacket<UnknownOp324Request>
{
    public static UnknownOp324Request Parse(ref PacketReader reader)
    {
        var unknown0 = AuditParse.ByteOrNeg(ref reader);
        return new UnknownOp324Request(unknown0, reader.Remaining);
    }
}

public sealed class UnknownOp324Handler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UnknownOp324Request>
{
    public void Handle(ClientSession session, UnknownOp324Request request)
    {
        _ = game;
        logger?.LogInformation(
            "[Market] 离开市场 op324 f0={Unknown0} playerId={PlayerId}",
            request.Unknown0, session.PlayerId);
    }
}

// op 325 UserMarketItemListReq：按条件请求用户市场物品列表（组包 0x62decc）。
// payload 前缀 E1 E1 E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：字段(分类/页/排序)对应未钉死。
public sealed record UserMarketItemListRequest(
    int Unknown0, int Unknown1, int Unknown2, int Unknown3, int RestLength)
    : IInboundPacket<UserMarketItemListRequest>
{
    public static UserMarketItemListRequest Parse(ref PacketReader reader)
    {
        var unknown0 = AuditParse.ByteOrNeg(ref reader);
        var unknown1 = AuditParse.ByteOrNeg(ref reader);
        var unknown2 = AuditParse.UInt16OrNeg(ref reader);
        var unknown3 = AuditParse.ByteOrNeg(ref reader);
        return new UserMarketItemListRequest(
            unknown0, unknown1, unknown2, unknown3, reader.Remaining);
    }
}

public sealed class UserMarketItemListHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketItemListRequest>
{
    public void Handle(ClientSession session, UserMarketItemListRequest request)
    {
        logger?.LogInformation(
            "[Market] 列表 op325 f={Unknown0}/{Unknown1}/{Unknown2}/{Unknown3} playerId={PlayerId}",
            request.Unknown0, request.Unknown1, request.Unknown2, request.Unknown3,
            session.PlayerId);
        MarketHandlerSupport.SendMarketLists(game, session);
    }
}

// op 326 UserMarketRegisterItemReq：输入价格确认后登记物品到用户市场出售（组包 0x632e33）。
// payload 前缀 E4 E4 E1 S（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：后两字段条件追加,触发条件与Str含义未钉死。
public sealed record UserMarketRegisterItemRequest(int ItemRef, int Price, int RestLength)
    : IInboundPacket<UserMarketRegisterItemRequest>
{
    public static UserMarketRegisterItemRequest Parse(ref PacketReader reader)
    {
        var itemRef = AuditParse.Int32OrNeg(ref reader);
        var price = AuditParse.Int32OrNeg(ref reader);
        return new UserMarketRegisterItemRequest(itemRef, price, reader.Remaining);
    }
}

public sealed class UserMarketRegisterItemHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketRegisterItemRequest>
{
    public void Handle(ClientSession session, UserMarketRegisterItemRequest request)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            session.Send(new UserMarketRegisterResultPacket(1, 0));
            return;
        }

        switch (game.Market.Register(profile, request.ItemRef, request.Price))
        {
            case MarketService.Result.Ok ok:
                session.Send(new UserMarketRegisterResultPacket(0, ok.Listing.Id));
                break;
            case MarketService.Result.Fail fail:
                logger?.LogInformation(
                    "[Market] 上架失败: {Reason} itemRef={ItemRef} price={Price}",
                    fail.Reason, request.ItemRef, request.Price);
                session.Send(new UserMarketRegisterResultPacket(1, 0));
                break;
        }
    }
}

// op 327 UserMarketStopSellingReq：确认后停止出售指定市场物品（组包 0x62c0af）。
// payload 前缀 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：已证实。等待锁：未知。未钉死点：E4为上架ID系推断。
public sealed record UserMarketStopSellingRequest(int ListingId, int RestLength)
    : IInboundPacket<UserMarketStopSellingRequest>
{
    public static UserMarketStopSellingRequest Parse(ref PacketReader reader)
    {
        var listingId = AuditParse.Int32OrNeg(ref reader);
        return new UserMarketStopSellingRequest(listingId, reader.Remaining);
    }
}

public sealed class UserMarketStopSellingHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketStopSellingRequest>
{
    public void Handle(ClientSession session, UserMarketStopSellingRequest request)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            session.Send(new UserMarketStopResultPacket(1, request.ListingId));
            return;
        }

        switch (game.Market.StopSelling(profile, request.ListingId))
        {
            case MarketService.Result.Ok:
                session.Send(new UserMarketStopResultPacket(0, request.ListingId));
                break;
            case MarketService.Result.Fail fail:
                logger?.LogInformation(
                    "[Market] 下架失败: {Reason} id={ListingId}", fail.Reason, request.ListingId);
                session.Send(new UserMarketStopResultPacket(1, request.ListingId));
                break;
        }
    }
}

// op 328 UserMarketItemListByNameReq：按名称请求用户市场物品列表（组包 0x62c1e1）。
// payload 前缀 S E2 E1（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：Str是物品名/卖家名、E2/E1含义未钉死。
public sealed record UserMarketItemListByNameRequest(
    string Keyword, int Unknown1, int Unknown2, int RestLength)
    : IInboundPacket<UserMarketItemListByNameRequest>
{
    public static UserMarketItemListByNameRequest Parse(ref PacketReader reader)
    {
        // 与原版一致：剩余不足 2B 时关键词为空串；声明串长越界抛协议异常（非审计包，不兜底）。
        var keyword = AuditParse.StringOrEmpty(ref reader);
        var unknown1 = AuditParse.UInt16OrNeg(ref reader);
        var unknown2 = AuditParse.ByteOrNeg(ref reader);
        return new UserMarketItemListByNameRequest(
            keyword, unknown1, unknown2, reader.Remaining);
    }
}

public sealed class UserMarketItemListByNameHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketItemListByNameRequest>
{
    public void Handle(ClientSession session, UserMarketItemListByNameRequest request)
    {
        logger?.LogInformation(
            "[Market] 搜索 op328 kw='{Keyword}' f={Unknown1}/{Unknown2} playerId={PlayerId}",
            request.Keyword, request.Unknown1, request.Unknown2, session.PlayerId);
        MarketHandlerSupport.SendMarketLists(game, session, request.Keyword);
    }
}

// op 329 UserMarketBuyReq：输入数量确认后购买市场物品（组包 0x62fc30）。
// payload 前缀 E1 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：高。等待锁：未知。未钉死点：E1为物品索引系推断。
public sealed record UserMarketBuyRequest(int Index, int Unknown1, int RestLength)
    : IInboundPacket<UserMarketBuyRequest>
{
    public static UserMarketBuyRequest Parse(ref PacketReader reader)
    {
        var index = AuditParse.ByteOrNeg(ref reader);
        var unknown1 = AuditParse.Int32OrNeg(ref reader);
        return new UserMarketBuyRequest(index, unknown1, reader.Remaining);
    }
}

public sealed class UserMarketBuyHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketBuyRequest>
{
    public void Handle(ClientSession session, UserMarketBuyRequest request)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            session.Send(new UserMarketBuyResultPacket(1, 0, 0));
            return;
        }

        switch (game.Market.Buy(profile, request.Index))
        {
            case MarketService.Result.Ok ok:
                session.Send(new UserMarketBuyResultPacket(
                    0, ok.Listing.ItemId, ok.Listing.Price));
                MarketHandlerSupport.SendBalance(game, session);
                break;
            case MarketService.Result.Fail fail:
                logger?.LogInformation(
                    "[Market] 购买失败: {Reason} index={Index} f1={Unknown1}",
                    fail.Reason, request.Index, request.Unknown1);
                session.Send(new UserMarketBuyResultPacket(1, 0, 0));
                break;
        }
    }
}

// op 330 UserMarketBuyConfirmReq：余额检查通过后疑购买/出价确认（组包 0x635a14）。
// payload 前缀 E4 E4（变长/条件字段见未钉死点，审计只解前缀并记剩余字节）。
// 置信度：推测。等待锁：未知。未钉死点：与op329分工、两E4含义未钉死。
public sealed record UserMarketBuyConfirmRequest(int ListingId, int NewPrice, int RestLength)
    : IInboundPacket<UserMarketBuyConfirmRequest>
{
    public static UserMarketBuyConfirmRequest Parse(ref PacketReader reader)
    {
        var listingId = AuditParse.Int32OrNeg(ref reader);
        var newPrice = AuditParse.Int32OrNeg(ref reader);
        return new UserMarketBuyConfirmRequest(listingId, newPrice, reader.Remaining);
    }
}

public sealed class UserMarketBuyConfirmHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<UserMarketBuyConfirmRequest>
{
    public void Handle(ClientSession session, UserMarketBuyConfirmRequest request)
    {
        var profile = game.Players.CurrentPlayer(session);
        if (profile is null)
        {
            session.Send(new UserMarketChangePriceResultPacket(
                1, request.ListingId, request.NewPrice));
            return;
        }

        switch (game.Market.ChangePrice(profile, request.ListingId, request.NewPrice))
        {
            case MarketService.Result.Ok:
                session.Send(new UserMarketChangePriceResultPacket(
                    0, request.ListingId, request.NewPrice));
                break;
            case MarketService.Result.Fail fail:
                logger?.LogInformation(
                    "[Market] 改价失败: {Reason} id={ListingId} price={NewPrice}",
                    fail.Reason, request.ListingId, request.NewPrice);
                session.Send(new UserMarketChangePriceResultPacket(
                    1, request.ListingId, request.NewPrice));
                break;
        }
    }
}
