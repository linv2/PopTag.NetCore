using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S PushMovableBoxReq (EN op 109 / 0x6D) —— 局内「推动可移动箱子」状态上报。
//
// 逆向结论 (CA.exe, Locale=EN / v18, 复现脚本 tools/rev_op109.py):
//   * 全 .text 内 C→S op 109 只有一个发包点: 0x00539D73, 位于 CGameMsgCache::OnTick
//     的每帧重发检查里；队列由 0x005393C2 填充，唯一调用者是角色移动/碰撞时
//     尝试推动方块的 0x0054CABA。所以它是「推箱子」而非旧表标注的准备就绪包。
//   * 载荷共 7 字节:
//       E2(boxSeq)    推箱子对象/序号
//       E1(gridX)     触发格 X
//       E1(gridY)     触发格 Y
//       E1(targetX)   箱子目标格 X
//       E1(targetY)   箱子目标格 Y
//       E1(slotId)    推箱子的角色槽位 (CGameMsgCache 队列下标, 不是玩家槽位;
//                     S→C op 142 只透传, 原样回放即可)
//     实测样本 A5 68 5B 59 5B 5E 5A => (1, 1,3, 1,4, 0)，即 slot 0 把箱子从 (1,3) 推到 (1,4)。
// 服务端处理: 客户端只做格子/占位校验然后入队, **没有本地位移预测**;
// 箱子位移的唯一实现只有 S→C op 142 的 handler。所以服务端必须把本包 7 字节
// 原样广播回所有人 (含推箱者本人), 箱子才会动（在 BattleSession.OnMovableBoxPush 内完成）。
// 宽容语义：包体不足 7B 静默丢弃，尾随字节忽略。
public sealed record PushMovableBoxRequest(
    bool IsWellFormed,
    int BoxSeq,
    int GridX,
    int GridY,
    int TargetX,
    int TargetY,
    int SlotId,
    int RestLength) : IInboundPacket<PushMovableBoxRequest>
{
    public const int PayloadLength = 7;

    public static PushMovableBoxRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new PushMovableBoxRequest(false, 0, 0, 0, 0, 0, 0, reader.Remaining);
        }

        var boxSeq = reader.ReadUInt16();
        var gridX = reader.ReadByte();
        var gridY = reader.ReadByte();
        var targetX = reader.ReadByte();
        var targetY = reader.ReadByte();
        var slotId = reader.ReadByte();
        return new PushMovableBoxRequest(
            true, boxSeq, gridX, gridY, targetX, targetY, slotId, reader.Remaining);
    }
}

public sealed class PushMovableBoxHandler(GameContext game)
    : IPacketHandler<PushMovableBoxRequest>
{
    public void Handle(ClientSession session, PushMovableBoxRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            return;
        }

        BattleHandlerSupport.BattleOf(session)?.OnMovableBoxPush(
            request.BoxSeq, request.GridX, request.GridY,
            request.TargetX, request.TargetY, request.SlotId);
    }
}
