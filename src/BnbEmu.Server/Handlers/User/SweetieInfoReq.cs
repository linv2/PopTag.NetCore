using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 288：他人装扮立绘查询。打开他人名片时，客户端在 op 73 名片
// InitData 尾部发送令牌串（op 73 结构 +0x2C 目标玩家名）。
// 服务端按目标名查档案回 S→C op 223 本人立绘数据（背景槽/进阶卡皮肤/角色/
// 纸娃娃物品清单）；空名或查无此人不回包，客户端立绘区保持空白不崩。
// 此前 op 73 该字段恒填空串且本 handler 空消费，故对方装扮形象恒空白。
public sealed record SweetieInfoRequest(string TargetName) : IInboundPacket<SweetieInfoRequest>
{
    public static SweetieInfoRequest Parse(ref PacketReader reader) => new(reader.ReadTokenString());
}

public sealed class SweetieInfoHandler(GameContext game) : IPacketHandler<SweetieInfoRequest>
{
    public void Handle(ClientSession session, SweetieInfoRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TargetName))
        {
            return;
        }

        var target = game.Players.FindByCharName(request.TargetName);
        if (target is null)
        {
            return;
        }

        session.Send(OtherUserAvatarPacket.FromDomain(target));
    }
}
