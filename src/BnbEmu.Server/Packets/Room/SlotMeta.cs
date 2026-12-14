using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// 房间槽位状态旗标（meta[0]）：封闭/房主/准备；观察者为 (state>>2)&7==7 的掩码形态。
// 注意 bit1 一位两用：准备阶段是房主，局内是地图脚本控制权，开局包必须保留。
public static class SlotFlag
{
    public const int Closed = 0x1;
    public const int Chief = 0x2;
    public const int Ready = 0x4;
    public const int Observer = 0x1C;
    public const int BomberMask = 0x3F;
    public const int ColorMask = 0x1F;
    public const int DefaultAiLevel = 2;
}

// 房间槽位 3B 元数据快照：[State 状态旗标, Bomber 角色低 6 位, Color 颜色/队伍低 5 位]。
// 领域层 Slot 尚未落地到目标时由调用方按此形状快照传入（与原 Slot.meta 一一对应）。
public sealed record SlotMeta(int State = 0, int Bomber = 0, int Color = 0)
{
    // 原始 3B（SetSlotState 用，未经变换直写）。
    public byte[] ToRawBytes() => new[]
    {
        (byte)(State & 0xFF),
        (byte)(Bomber & SlotFlag.BomberMask),
        (byte)(Color & SlotFlag.ColorMask),
    };

    // ssdEncode 变换后的 3B（SetPlayer/SetPlayerReadyResult 用，客户端 sub_75DAF0 解码）。
    internal void WriteEncoded(ref PacketWriter writer) =>
        writer.WriteRawBytes(SsdCodec.Encode(ToRawBytes()));
}
