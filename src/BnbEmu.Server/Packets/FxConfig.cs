using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 212：特效与角色可用性配置（进频道握手推送，20B；两份客户端 handler 读序一致）。
// FxDynMapChecksum 为 fxdynmapinfo 资料校验戳（与 op 210 同源实时派生，判本地缓存是否当前版本）；
// HighLevelMacroDetect 为反外挂巨集侦测开关（客户端只存不读，抓包 0）；
// ReservedU16/ReservedU32 客户端存而不用、语义未定（TODO 待逆向确认），保持抓包常数 22/1；
// Characters 为可用角色 id 表（客户端据此判 10~13 等角色可用性）。
public sealed record FxConfigPacket(
    int? FxDynMapChecksum = null,
    int HighLevelMacroDetect = 0,
    int ReservedU16 = 22,
    int ReservedU32 = 1,
    IReadOnlyList<int>? Characters = null) : OutboundPacket
{
    public int? FxDynMapChecksum { get; init; } = FxDynMapChecksum ?? FxdynMapInfo.Checksum;

    public IReadOnlyList<int> Characters { get; init; } =
        Characters?.ToArray() ?? new[] { 0, 1, 2, 3, 4, 6, 8, 9 };

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(FxDynMapChecksum!.Value);
        writer.WriteByte(HighLevelMacroDetect);
        writer.WriteUInt16(ReservedU16);
        writer.WriteInt32(ReservedU32);
        writer.WriteByte(Characters.Count);
        foreach (var charId in Characters)
        {
            writer.WriteByte(charId);
        }
    }
}
