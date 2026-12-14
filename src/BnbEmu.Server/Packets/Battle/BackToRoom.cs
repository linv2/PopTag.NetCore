using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 155：对局结束回房间（局内分发器 case 155 是 stage 13 唯一切阶段出口；
// op 97 在局内会被静默丢弃）。客户端结果窗无本地超时，回房完全靠服务端下令。
// 包体：E1(ChState) + 3×(E1(1) 短分支标志 + E1(state) + E1(x=0) + E1(y=0))；
// SlotStates 为房间前 3 槽真实状态字节（0x01 关闭/0x02 房主/0x04 准备），不足补 0。
// 只靠本包房间可能降级，调用方通常在其后补推整条房间链。
public sealed record BackToRoomPacket(IReadOnlyList<int> SlotStates, int ChState = 0) : OutboundPacket
{
    public IReadOnlyList<int> SlotStates { get; init; } = SlotStates.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(ChState);
        for (var i = 0; i < 3; i++)
        {
            writer.WriteByte(1);
            writer.WriteByte(i < SlotStates.Count ? SlotStates[i] : 0);
            writer.WriteByte(0);
            writer.WriteByte(0);
        }
    }
}
