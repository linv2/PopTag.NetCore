using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 用户市场结果包组（CUserMarketStage 分发器 0x631C78）：Result 0=成功，失败码待真机试暂统一 1（TODO）。

// S→C op 308：上架结果 E2(Result)+E4(ListingId)，成功后客户端自动刷新。
public sealed record UserMarketRegisterResultPacket(int Result, int ListingId) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Result);
        writer.WriteInt32(ListingId);
    }
}

// S→C op 309：下架结果 E2(Result)+E4(ListingId)。
public sealed record UserMarketStopResultPacket(int Result, int ListingId) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Result);
        writer.WriteInt32(ListingId);
    }
}

// S→C op 311：改价结果 E2(Result)+E4(ListingId)+E4(NewPrice)。
public sealed record UserMarketChangePriceResultPacket(int Result, int ListingId, int NewPrice) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Result);
        writer.WriteInt32(ListingId);
        writer.WriteInt32(NewPrice);
    }
}

// S→C op 312：成交结果 E2(Result)+E4(ItemId)+E4(Price)+8B 保留（日期/double 未钉死填 0，TODO）。
public sealed record UserMarketBuyResultPacket(int Result, int ItemId, int Price) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Result);
        writer.WriteInt32(ItemId);
        writer.WriteInt32(Price);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
    }
}

// S→C op 305：市场金币余额同步 E4(Lucci)（疑似，待真机确认 TODO）。
public sealed record UserMarketLucciSyncPacket(int Lucci) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteInt32(Lucci);
}

// S→C op 306：市场点券余额同步 E4(Cash)（疑似，待真机确认 TODO）。
public sealed record UserMarketCashSyncPacket(int Cash) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteInt32(Cash);
}
