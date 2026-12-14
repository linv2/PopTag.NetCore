using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 111：开始游戏请求（C→S op 92）的应答/拒绝原因，包体仅 E1(Code)。
// 0/1 成功（锁 UI 等切场景）；2..8/10/13/14/15/18..20/22/23/24 失败弹本地化原因并解锁；
// 其余值客户端 default 直接返回（不提示不解锁卡灰），服务端切勿发。
public sealed record StartGameResultPacket(int Code = StartGameResultPacket.Ok) : OutboundPacket
{
    public const int Ok = 0;

    // 与 0 同分支，语义差异未钉死（推测主管代管放行），正常无需发。
    public const int OkDeferred = 1;

    public override void Write(ref PacketWriter writer) => writer.WriteByte(Code);
}
