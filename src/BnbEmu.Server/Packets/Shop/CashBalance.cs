using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 201：点券余额同步（商城舞台 case 201 → sub_5CFE29 写 Cash 数组并刷新 UI）。
// 包体 E4(Cash) + E4(Extra)：Extra 为 feature 16 分支的尾字段安全值，
// 本地 feature mask 含 4 时客户端改走 E1 分支（未实测，默认配置未启用）。
public sealed record CashBalancePacket(int Cash, int Extra = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(Cash);
        writer.WriteInt32(Extra);
    }
}
