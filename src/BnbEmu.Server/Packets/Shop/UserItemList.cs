using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 320：商城单件入包（不是背包列表，一次一件）。
// E1(PlayerIndex) + E4(ItemId 商城商品 id) + E4(Param) + E4(Hours 有效小时，0 按 160*24)
// + E1(A) + E1(B)；只能在商城舞台发，目录未加载时客户端查不到定义整条丢弃。
// 背包全量同步走 op 198。
public sealed record UserItemListPacket(
    int ItemId,
    int PlayerIndex = 0,
    int Param = 1,
    int Hours = 0,
    int A = 1,
    int B = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(PlayerIndex);
        writer.WriteInt32(ItemId);
        writer.WriteInt32(Param);
        writer.WriteInt32(Hours);
        writer.WriteByte(A);
        writer.WriteByte(B);
    }
}
