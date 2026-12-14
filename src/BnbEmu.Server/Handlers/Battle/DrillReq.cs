using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S DrillReq (EN op 124 / 0x7C) —— 局内「电钻 (Drill) 打掉面前方块」请求。
//
// 逆向结论 (CA.exe, Locale=EN / v18):
//   * 物品属性表 fx/Attr/ItemAttr 里 action 栏 (=27) 对应 `Drill`；
//     物品使用分派器 0x0065E4E3 case 27 → 0x0046636B (**本包 op 124**)。
//   * 0x0046636B 沿角色朝向 trace 出**目标格**（面前那一格），目标格可破坏时播音效后发包；
//     **没有本地销毁、没有本地动作**。
//   * 载荷 3B:
//       E1(gridX)   目标格行 (0..12)
//       E1(gridY)   目标格列 (0..14)
//       E1((slotId << 4) | (dir & 0x0F))    角色槽位 << 4 | 朝向 0..3
//     实测样本: 5F 5F 5B → x=5 y=5 slot=0 dir=1；5A 5E 5A → x=0 y=4 slot=0 dir=0。
//   * ⚠️ 必须由服务端下发 S→C op 156 DrillResult 才会真的消块, 对**所有人**都要发,
//     含使用者本人（在 BattleSession.OnDrill 内完成）。
// 宽容语义：包体不足 3B 静默丢弃，尾随字节忽略。
public sealed record DrillRequest(
    bool IsWellFormed, int GridX, int GridY, int SlotId, int Direction, int RestLength)
    : IInboundPacket<DrillRequest>
{
    public const int PayloadLength = 3;

    public static DrillRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new DrillRequest(false, 0, 0, 0, 0, reader.Remaining);
        }

        var gridX = reader.ReadByte();
        var gridY = reader.ReadByte();
        var packed = reader.ReadByte();
        return new DrillRequest(
            true, gridX, gridY, packed >> 4, packed & 0x0F, reader.Remaining);
    }
}

public sealed class DrillHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<DrillRequest>
{
    public void Handle(ClientSession session, DrillRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op124] drill: grid=({GridX},{GridY}) slot={SlotId} dir={Direction}",
                request.GridX, request.GridY, request.SlotId, request.Direction);
        }

        BattleHandlerSupport.BattleOf(session)?.OnDrill(
            request.GridX, request.GridY, request.SlotId, request.Direction);
    }
}
