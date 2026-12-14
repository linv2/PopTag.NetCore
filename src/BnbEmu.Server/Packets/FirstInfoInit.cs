using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 2：csysstr.ssd 系统字串字典（首连主动推送 start.pcap sq=46，CLoginPool::OnAskFirstInfo）。
// 包体 = Encode1Bool(true) + Encode4(块长) + SSD 块；内容与序列化由 Data.CsysStr 定义，
// 实体快照线上块字节（WireBlock），长度随字典变化仅要求非空。
public sealed record FirstInfoInitPacket(byte[]? WireBlock = null) : OutboundPacket
{
    public byte[] WireBlock { get; init; } = Validate(WireBlock ?? CsysStr.WireBlock);

    private static byte[] Validate(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            throw new ArgumentException("FirstInfoInit 块字节不能为空", nameof(bytes));
        }

        return bytes.ToArray();
    }

    public override string ToString() => $"FirstInfoInitPacket {{ WireBlock = <{WireBlock.Length}B> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteBoolean(true); // 有新块（0=沿用本地 csysstr.ssd）
        writer.WriteInt32(WireBlock.Length);
        writer.WriteRawBytes(WireBlock);
    }
}
