using Microsoft.Extensions.Logging;
using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// ============================================================================
// C→S op 133: 地图脚本炮台炸弹请求 (CMapActionBomb::Execute -> sub_550134)
// ============================================================================
// 触发: 地图 .bin 尾部 <mapscript> 的 <time ms="N"><bomb .../></time> 到点。
//       每个 <bomb> 是一个 CMapActionBomb 对象，由**客户端**完成「挑格子」：
//         扫矩形或全图，过滤掉墙/箱子/道具/玩家/已有泡, 洗牌后取前 count 个
//         → 一格都不剩就整条不发。
//       所以服务端收到的 cells 就是「这一炮要落哪几格」的最终答案，
//       服务端只做校验 + 广播，**不得自己编格子**。
// 载荷 (PangLand15 count=1 时恰好 10B):
//   E1  count          本次要生成的泡数, 1..225 (15x15)
//   E2  y              炮口像素 Y (<bomb y>)
//   E2  x              炮口像素 X (<bomb x>)
//   E1  power          1..15 (<bomb power>), 进 op 139 bombFlags 低 4 位
//   E2  state          3/4 (<bomb state>), 客户端自身不消费, 原样透传
//   count × { E1 row, E1 col }     落点格（先行后列）
// 门控: 客户端只在地图脚本控制权持有者处发本包；服务端同样只认房主
//       (SlotFlags.Chief = 0x2, 与「地图脚本控制权」是同一位)。
// 回应: 对每一格广播一条 S→C op 139 (MapScriptBomb), slotId=8 + 炮口像素 + 落点格;
//       发起者本地不预建泡, 必须一并广播给它（在 BattleSession.OnMapScriptBombs 内完成）。
//
// 宽松校验（非法/越界 IsWellFormed=false，只消费不下发，绝不因坏包断线）：
// 格子 0..14 是客户端自己的扫描上限；精确边界由 MapTemplate.ContainsCell 在派发前再查。
public sealed record MapScriptBombRequest(
    bool IsWellFormed,
    int Power,
    int SourceX,
    int SourceY,
    int State,
    IReadOnlyList<(int Row, int Col)> Cells,
    int RestLength) : IInboundPacket<MapScriptBombRequest>
{
    public static MapScriptBombRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < 8)
        {
            return new MapScriptBombRequest(false, 0, 0, 0, 0, [], reader.Remaining);
        }

        var count = reader.ReadByte();
        if (count is < 1 or > 225 || reader.Remaining != 7 + count * 2)
        {
            return new MapScriptBombRequest(false, 0, 0, 0, 0, [], reader.Remaining);
        }

        var y = reader.ReadUInt16();
        var x = reader.ReadUInt16();
        var power = reader.ReadByte();
        var state = reader.ReadUInt16();
        if (x is < 0 or > 599 || y is < 0 or > 599
            || power is < 1 or > 15 || state is < 0 or > 4)
        {
            return new MapScriptBombRequest(
                false, power, x, y, state, [], reader.Remaining);
        }

        var cells = new List<(int Row, int Col)>(count);
        for (var i = 0; i < count; i++)
        {
            cells.Add((reader.ReadByte(), reader.ReadByte()));
        }

        if (cells.Any(cell => cell.Row is < 0 or > 14 || cell.Col is < 0 or > 14))
        {
            return new MapScriptBombRequest(
                false, power, x, y, state, cells, reader.Remaining);
        }

        return new MapScriptBombRequest(
            true, power, x, y, state, cells, reader.Remaining);
    }
}

public sealed class MapScriptBombHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<MapScriptBombRequest>
{
    public void Handle(ClientSession session, MapScriptBombRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            return;
        }

        var room = BattleHandlerSupport.RoomOf(session);
        var battle = room?.Battle;
        if (room is null || battle is null)
        {
            return;
        }

        // 双重门控: 客户端已按地图脚本控制权门控, 服务端再兜一层, 防止伪造包在非炮台图上造泡。
        var slotIndex = BattleHandlerSupport.SlotIndexOf(room, session);
        if (slotIndex < 0)
        {
            return;
        }

        if (!BattleHandlerSupport.IsChief(room, slotIndex))
        {
            logger?.LogWarning(
                "[MapScriptBombReq] 非地图脚本控制权的槽位 {SlotIndex} 尝试开炮, 忽略", slotIndex);
            return;
        }

        var activeMapId = room.ActiveMapId;
        var template = MapCatalog.Of(activeMapId);
        if (template is not null && !template.HasMapScriptBombs)
        {
            logger?.LogWarning(
                "[MapScriptBombReq] {MapName} 没有 <bomb> 脚本却收到 op 133, 忽略", template.Name);
            return;
        }

        battle.OnMapScriptBombs(
            session, activeMapId, request.Power,
            request.SourceX, request.SourceY, request.State, request.Cells);
    }
}
