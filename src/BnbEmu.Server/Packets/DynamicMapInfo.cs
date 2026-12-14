using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 210：CDynamicMapMan 动态地图表（进频道握手推送，客户端写盘 fxdynmapinfo.ssd）。
// 包体模板字节 = Encode4(块长) + SSD 块，由 Data.FxdynMapInfo 从同一份记录表实时序列化
// （与 mapId→地图名反查共用唯一事实源）；实体快照该字节串，长度随记录表变化不做固定校验，
// 仅要求至少含 4B 长度前缀。基准 cap/chan_s2c_op210_24123B_0.bin。
public sealed record DynamicMapInfoPacket(byte[]? TemplateBytes = null) : OutboundPacket
{
    public byte[] TemplateBytes { get; init; } = Validate(TemplateBytes ?? FxdynMapInfo.PacketBlob);

    private static byte[] Validate(byte[] bytes)
    {
        if (bytes.Length < 4)
        {
            throw new ArgumentException($"DynamicMapInfo 模板字节至少 4B（长度前缀），实得 {bytes.Length}", nameof(bytes));
        }

        return bytes.ToArray();
    }

    public override string ToString() => $"DynamicMapInfoPacket {{ TemplateBytes = <{TemplateBytes.Length}B> }}";

    public override void Write(ref PacketWriter writer) => writer.WriteRawBytes(TemplateBytes);
}
