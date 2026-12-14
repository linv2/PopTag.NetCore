using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 55：字符串表/过滤词库版本修订号上报。客户端在登录认证成功后进入频道列表界面时发送，
// 载荷为 3 个 Encode4（字符串表 / 任务字符串表 / 脏话词库的本地 SSD 版本校验和）。
// 服务端连发频道列表推送 [11 ChannelsExtraInfo, 13 ChannelsState, 12 ChannelsNotice]，
// 缺少它登录后无法进频道选择界面。版本号本身不校验。
public sealed record StringTableRevisionRequest(
    int StringTableRev,
    int QuestStringRev,
    int CurseFilterRev) : IInboundPacket<StringTableRevisionRequest>
{
    public static StringTableRevisionRequest Parse(ref PacketReader reader)
    {
        var stringTableRev = reader.ReadInt32();
        var questStringRev = reader.ReadInt32();
        var curseFilterRev = reader.ReadInt32();
        return new StringTableRevisionRequest(stringTableRev, questStringRev, curseFilterRev);
    }
}

public sealed class StringTableRevisionHandler(GameContext game) : IPacketHandler<StringTableRevisionRequest>
{
    public void Handle(ClientSession session, StringTableRevisionRequest request)
    {
        session.Send(
            ChannelsExtraInfoPacket.FromDomain(game.Config),
            ChannelsStatePacket.FromDomain(game.Config),
            new ChannelsNoticePacket(
                NoticeTitle: "欢迎来到泡泡堂！",
                Messages: [new NoticeMessage(Text: "欢迎来到泡泡堂！")]));
    }
}
