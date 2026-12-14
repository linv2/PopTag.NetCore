using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 14：频道游戏状态（CCenterProcess::MakeChannelsGameStatePacket）。
// TailOnes：大厅握手推送变体少一个尾部 E1(1) 传 2（9B 载荷）；默认 3 为 OnConnEstablished 推送版（10B）。
// 首字节 11 与 ChangeStage 的大厅 StageId 同值，4 对应频道状态字段，其余语义未知原样重放（TODO 待逆向确认）。
public sealed record ChannelsGameStatePacket(int TailOnes = 3) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(11);
        writer.WriteByte(4);
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteByte(0);
        for (var i = 0; i < TailOnes; i++)
        {
            writer.WriteByte(1);
        }
    }
}
