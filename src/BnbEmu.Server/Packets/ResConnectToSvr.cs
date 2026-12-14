using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 7：选择频道的回应（CLoginPool::OnCenterResConnectToSvr）。
// C 发 op 6 ReqConnectToSvr 后回 op 7（非 6）：E1(Success) + E1(ChannelId) + E4(Idx 回显请求值)
// + E4(ServerIp) + E2(Port)；客户端收到后关登录连接、新开连接 IP:Port 并以 op 7 为首包。
// ServerIp 就是进频道要连的地址（不会被 op 1/op 11 地址覆盖），换网段须与登录服务器表一致。
// 失败时仅 E1(0)，客户端弹框进频道失败。Port：english 3838 / china 3848。
public sealed record ResConnectToSvrPacket(
    bool Success,
    int ChannelId,
    int Idx,
    string ServerIp = "127.0.0.1",
    int Port = 3838) : OutboundPacket
{
    // 从配置快照 ServerIp（china 时端口 3848）。
    public static ResConnectToSvrPacket FromDomain(
        AppConfig config, bool success, int channelId, int idx, bool china = false) => new(
        success, channelId, idx, config.Network.ServerIp,
        china ? ServerConstants.ChinaTcpPort : ServerConstants.EnglishTcpPort);

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Success ? 1 : 0);
        if (!Success)
        {
            return;
        }

        var parts = ServerIp.Split('.');
        if (parts.Length != 4)
        {
            throw new ArgumentException($"不是 IPv4 地址：{ServerIp}", nameof(ServerIp));
        }

        var octets = parts.Select(part =>
        {
            var value = int.Parse(part);
            if (value is < 0 or > 255)
            {
                throw new ArgumentException($"ServerIp 段越界：{ServerIp}", nameof(ServerIp));
            }

            return value;
        }).ToArray();
        var serverIpBin = (octets[0] << 24) | (octets[1] << 16) | (octets[2] << 8) | octets[3];

        writer.WriteByte(ChannelId);
        writer.WriteInt32(Idx);
        writer.WriteInt32(serverIpBin);
        writer.WriteUInt16(Port);
    }
}
