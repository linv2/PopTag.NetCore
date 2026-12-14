using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 任务配置条目（CQuestConfigTable 单项）：QuestId 编号、QuestName 标识名（令牌变换下发）、Status 状态标志。
public sealed record QuestConfigEntry(int QuestId, string QuestName, int Status = 0)
{
    internal void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(QuestId);
        var nameBytes = QuestName.Length == 0 ? Array.Empty<byte>() : SsdCodec.EncodeName(QuestName);
        writer.WriteUInt16(nameBytes.Length);
        writer.WriteRawBytes(nameBytes);
        writer.WriteByte(Status);
    }
}

// S→C op 78：任务配置表（CSelectServerStage::OnPacket → CQuestConfigTable 解析）。
// 包体 = Encode4(count) + N×条目；count<=0 客户端直接返回。处理完客户端主动发 op 81 触发大厅握手推送。
public sealed record QuestConfigTablePacket(IReadOnlyList<QuestConfigEntry>? Quests = null) : OutboundPacket
{
    public IReadOnlyList<QuestConfigEntry> Quests { get; init; } =
        Quests?.ToArray() ?? Array.Empty<QuestConfigEntry>();

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(Quests.Count);
        foreach (var quest in Quests)
        {
            quest.Write(ref writer);
        }
    }
}

// S→C op 78 兼容别名变体（原 Unk78Result = 空任务表）。TODO 语义已确认为任务表，保留原名供注册表映射。
public sealed record Unk78ResultPacket : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteInt32(0);
}
