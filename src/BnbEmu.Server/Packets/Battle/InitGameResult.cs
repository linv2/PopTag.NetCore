using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 169：结算初始化（处理 0x0055856A，15B）。
// E1(Mode=1 触发结算文档与 UI) + E4(Unk4) + E2(MapId bonus 地图) + 8×E1 槽位阵营标识。
// TODO Unk4 语义未确认。
public sealed record InitGameResultPacket(
    int Mode = 1,
    int Unk4 = 0,
    int MapId = 66,
    IReadOnlyList<int>? SlotTeams = null) : OutboundPacket
{
    public IReadOnlyList<int> SlotTeams { get; init; } = SlotTeams?.ToArray() ?? new int[8];

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Mode);
        writer.WriteInt32(Unk4);
        writer.WriteUInt16(MapId);
        for (var i = 0; i < 8; i++)
        {
            writer.WriteByte(i < SlotTeams.Count ? SlotTeams[i] : 0);
        }
    }
}

// S→C op 169 变体 Mode=2：怪物模式局内无缝切图换盘（不退房间、不重建舞台，
// 按 NativeMapId 加载下一小关并维持槽号 2；加载后客户端发 op 131，服务端再补 op 136+178）。
public sealed record MonsterNextBoardPacket(
    int NativeMapId,
    int RandomSeed,
    int EventNpcFlag = 0,
    int Flag2 = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(2);
        writer.WriteInt32(RandomSeed);
        writer.WriteUInt16(NativeMapId);
        writer.WriteUInt16(EventNpcFlag);
        writer.WriteByte(Flag2);
    }
}
