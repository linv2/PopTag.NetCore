using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 0：握手 banner（20B 明文帧，帧层以 encrypted=false 写出；三次抓包逐字节一致）。
// Version：EN 期望 18、china 期望 63，客户端启动连接精确相等比较，故 china 端口传 ChinaVersion。
public sealed record ConnEstablishedPacket(int Version = ServerConstants.Version) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0); // 状态/魔数
        writer.WriteUInt16(Version); // 最低支持协议版本
        writer.WriteUInt16(Version); // 当前服务端协议版本（客户端实际比较这一项）
        writer.WriteInt32(0); // 报文偏移/加密参数
        writer.WriteBoolean(true); // 开启扩展握手选项
        writer.WriteByte(0); // 保留
        writer.WriteString(""); // 扩展配置串（空，占 2B 长度）
        writer.WriteInt32(55); // fxdynimginfo.ssd 版本号
        writer.WriteBoolean(false); // 扩展/认证标志
        writer.WriteUInt16(0); // 扩展特性字
    }
}
