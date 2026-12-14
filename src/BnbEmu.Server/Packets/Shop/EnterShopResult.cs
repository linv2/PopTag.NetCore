using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Shop;

// S→C op 259：商城连接与进入许可（CShopConnectionMan::OnPacket）。
// E1(1 成功清等待锁触发后续请求 / 0 失败弹 CannotConnectToShopServer)。
public sealed record EnterShopResultPacket(bool Success = true) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(Success ? 1 : 0);
}
