using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 138：水泡状态/引爆（处理 0x5481BD）。
// E1(count) + N×(E2(BombId) + E1(State) + State=0 时 E4(Param))。
public sealed record SetBombStatePacket(int BombId, int State = 0, int Param = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(1);
        writer.WriteUInt16(BombId);
        writer.WriteByte(State);
        if (State == 0)
        {
            writer.WriteInt32(Param);
        }
    }
}

// S→C op 138 批量变体：同 State/Param 一次下发多颗。
public sealed record SetBombStateBatchPacket(
    IReadOnlyList<int> BombIds, int State = 0, int Param = 0) : OutboundPacket
{
    public IReadOnlyList<int> BombIds { get; init; } = BombIds.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(BombIds.Count);
        foreach (var id in BombIds)
        {
            writer.WriteUInt16(id);
            writer.WriteByte(State);
            if (State == 0)
            {
                writer.WriteInt32(Param);
            }
        }
    }
}
