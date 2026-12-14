using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 141：水泡踢/抛移动广播（处理器 0x54BD14 只读 7B）。
// E1((Action<<4)|(SlotId&0xF)) + E2(BombId) + E1(OldX) + E1(OldY) + E1(X) + E1(Y)；
// Action 0..3 抛掷弹跳到 (X,Y)，4..15 滑行（方向=Action-4）；与 C→S op 107 的 kind 对应，
// 回应即请求包体去末尾 E2(ms) 的前 7 字节。OldX 仅校验、OldY 读后丢弃。
public sealed record BombKickThrowPacket(
    int SlotId,
    int BombId,
    int X,
    int Y,
    int? OldX = null,
    int? OldY = null,
    int Action = 0) : OutboundPacket
{
    public int? OldX { get; init; } = OldX ?? X;
    public int? OldY { get; init; } = OldY ?? Y;

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte((Action << 4) | (SlotId & 0x0F));
        writer.WriteUInt16(BombId);
        writer.WriteByte(OldX!.Value);
        writer.WriteByte(OldY!.Value);
        writer.WriteByte(X);
        writer.WriteByte(Y);
    }
}
