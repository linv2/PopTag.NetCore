using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 66：用户受限状态校验 / 资料查询请求。
// - 查看自己：令牌串(我的角色名) + E1(1) + E1(slotIndex)。首次点击 MyPage 时客户端同时发
//   op 301/73/66，后续再次点击内部标志已锁定、跳过 op 73 只发 op 301 与 op 66；
//   服务端在 isMe==1 时下发自己名片（op 122 + op 73，500ms 防抖）唤醒弹窗。
// - 查看他人：令牌串(目标角色名) + E1(0)（后面没有 slotIndex）；
//   下发 isSelf=false 的 op 73 展示他人名片。
public sealed record UserRestrictRequest(string CharName, int IsMe, int SlotIndex)
    : IInboundPacket<UserRestrictRequest>
{
    public static UserRestrictRequest Parse(ref PacketReader reader)
    {
        var charName = reader.ReadTokenString();
        var isMe = reader.ReadByte();
        var slotIndex = isMe == 1 ? reader.ReadByte() : 0;
        return new UserRestrictRequest(charName, isMe, slotIndex);
    }
}

public sealed class UserRestrictHandler(GameContext game, ILogger<UserRestrictHandler>? logger = null)
    : IPacketHandler<UserRestrictRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<UserRestrictHandler>.Instance;

    public void Handle(ClientSession session, UserRestrictRequest request)
    {
        if (request.IsMe == 1)
        {
            UserInfoSender.SendUserInfo(game, session, request.SlotIndex, _logger);
        }
        else
        {
            UserInfoSender.SendOtherUserInfo(game, session, request.CharName);
        }
    }
}
