using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// 商城购买结果码：0 普通成功、22 礼包/赠送、2/31 亦带到期时间；
// 非 0/2/22/31 为错误码（客户端弹窗解等待锁，不再读到期时间）。
public static class BuyResult
{
    public const int Success = 0;
    public const int Error = 1;
    public const int Duplicate = 4;
    public const int AlreadyHave = 33;
    public const int Ok = 202;
}

// S→C op 202：商城购买结果（CShopStageNew::OnPacket case 202 → sub_5D171B）。
// 包体 E1(Type) + 成功类再跟 8B 到期时间（两 E4 高/低字，0=永久）。
public sealed record BuyItemResultPacket(int Type = BuyResult.Success, long Expire = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Type);
        if (Type is 0 or 2 or 22 or 31)
        {
            writer.WriteInt32((int)(Expire >> 32));
            writer.WriteInt32((int)(Expire & 0xFFFFFFFFL));
        }
    }
}
