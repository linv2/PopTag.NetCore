using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 55：字符串表/过滤词库版本修订号上报。客户端在登录认证成功后进入频道列表界面时发送，
// 载荷为 3 个 Encode4（字符串表 / 任务字符串表 / 脏话词库的本地 SSD 版本校验和）。
// 服务端连发频道列表推送 [11 ChannelsExtraInfo, 13 ChannelsState, 12 ChannelsNotice]，
// 缺少它登录后无法进频道选择界面。版本号本身不校验。
//
// 单频道说明：频道表只剩一条（ChannelCatalog），但不能在此主动下发
// S→C op 7 ResConnectToSvr 跳过选择界面。客户端 op 7 处理（0x627119）有硬门控：
// 选频道舞台连接状态 [stage+0x4954] 必须为 1（等待 op 7），而该状态只有用户点击
// 频道、客户端本地置位后发 C→S op 6 的路径才设置（0x626CE4 唯一置位点）；
// 登录舞台甚至没有 op 7 处理分支。2026-12-17 实测主动 op 7 被静默丢弃，
// 若改到选频道舞台后下发则会弹错误对话框。故服务端只在收到 op 6 后回 op 7
// （ReqConnectToSvrHandler）；真自动进入需客户端补丁放宽门控，届时再恢复主动下发。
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
