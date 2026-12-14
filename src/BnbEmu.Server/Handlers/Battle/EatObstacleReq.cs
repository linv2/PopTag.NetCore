using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S EatObstacleReq (EN op 111 / 0x6F, CA.exe 0x00539C38)
// 玩家或 AI 踩到地面障碍物 (香蕉皮/图钉/地雷/陷阱) 时发送 (3 字节):
//   E1 slotId / E1 gridX / E1 gridY
// 服务端回显 S→C op 144 EatObstacleResult (CA.exe 0x0054A684) 触发障碍物效果并移除该障碍物
// （广播在 BattleSession.ConsumeObstacle 内完成）。
// 字段无条件读取：截断包与原版一致抛协议异常，不宽容。
public sealed record EatObstacleRequest(int SlotId, int GridX, int GridY)
    : IInboundPacket<EatObstacleRequest>
{
    public static EatObstacleRequest Parse(ref PacketReader reader) =>
        new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
}

public sealed class EatObstacleHandler(GameContext game) : IPacketHandler<EatObstacleRequest>
{
    public void Handle(ClientSession session, EatObstacleRequest request)
    {
        _ = game;
        BattleHandlerSupport.BattleOf(session)?.ConsumeObstacle(
            request.SlotId, request.GridX, request.GridY);
    }
}
