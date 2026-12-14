using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// 局内角色开局出场动画结束确认请求 (C→S op 172)
// 逆向定位:
//   CA.exe 0x00468CE8 (CBomber 状态机 case 24): 当角色开局出场动画 (action=24) 播完 (v93 == 2)
//   并调用 vtable[23](15) 切换到待机态 action=15、解锁本地操作时立即触发。
// 载荷: 0 字节 (空载荷数据包)。
// 客户端向服务器确认开局出场动画已结束，用于精确解锁服务端 Bot 行动（防止 Bot 提前发 UDP Move 抢跑）。
public sealed record BomberActionAckRequest(int PayloadLength)
    : IInboundPacket<BomberActionAckRequest>
{
    public static BomberActionAckRequest Parse(ref PacketReader reader) => new(reader.Remaining);
}

public sealed class BomberActionAckHandler(GameContext game)
    : IPacketHandler<BomberActionAckRequest>
{
    public void Handle(ClientSession session, BomberActionAckRequest request)
    {
        _ = game;
        _ = request;
        BattleHandlerSupport.BattleOf(session)?.OnIntroFinished();
    }
}
