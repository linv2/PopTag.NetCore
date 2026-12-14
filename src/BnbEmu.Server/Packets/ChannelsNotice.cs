using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 滚动系统公告条目：Type 消息类型（u8）、Flag 显示标志/颜色（u8）、Text 内容。
public sealed record NoticeMessage(int Type = 0, int Flag = 0, string Text = "");

// S→C op 12：频道/服务器选择界面公告与 PPL 广告（CSelectServerStage::OnPacket case 12 → 0x6228A5）。
// 整包 = Encode4(块长) + SSD 块（无 Encode1Bool 前缀）；块内字符串为 u32 LE 串长（ReadString）。
// 块体：NoticeTitle 横幅公告 → Param1..3 公告属性 → PplType 广告类型（1=两 URL 串，2=一个 u16 参数）
// → Messages 滚动公告（先清后逐条加）→ TailStatus 触发刷新公告界面。
// 默认空块 21B 与 login.pcap sq=52 抓包逐字节一致，末字节线上 0x5A 是 1B 余数变换结果而非额外字段。
public sealed record ChannelsNoticePacket(
    string NoticeTitle = "",
    int Param1 = 0,
    int Param2 = 0,
    int Param3 = 0,
    int PplType = 0,
    string PplUrl1 = "",
    string PplUrl2 = "",
    int PplParam = 0,
    IReadOnlyList<NoticeMessage>? Messages = null,
    int TailStatus = 0) : OutboundPacket
{
    public IReadOnlyList<NoticeMessage> Messages { get; init; } =
        Messages?.ToArray() ?? Array.Empty<NoticeMessage>();

    public override void Write(ref PacketWriter writer)
    {
        var plain = PacketEncoding.BuildPlain(w =>
        {
            w.WriteSmartString(NoticeTitle);
            w.WriteUInt16LittleEndian(Param1);
            w.WriteUInt16LittleEndian(Param2);
            w.WriteUInt16LittleEndian(Param3);
            w.WriteUInt8(PplType);
            switch (PplType)
            {
                case 1:
                    w.WriteSmartString(PplUrl1);
                    w.WriteSmartString(PplUrl2);
                    break;
                case 2:
                    w.WriteUInt16LittleEndian(PplParam);
                    break;
            }

            w.WriteUInt16LittleEndian(Messages.Count);
            foreach (var message in Messages)
            {
                w.WriteUInt8(message.Type);
                w.WriteUInt8(message.Flag);
                w.WriteSmartString(message.Text);
            }

            w.WriteUInt16LittleEndian(TailStatus);
        });
        var blob = PacketEncoding.SsdBlob(plain, compress: false);
        writer.WriteInt32(blob.Length);
        writer.WriteRawBytes(blob);
    }
}
