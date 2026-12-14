using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// 金银岛的金钱堆格子被炸到时，客户端上报 (C→S op 134)。
//
// 真身是 CGOTileLucci 的被炸回调 sub_578D5A：金钱瓦片翻开状态被炸时变成空壳，
// 只有「地图脚本控制权」(房主) 才发包：以瓦片为中心 5×5 挑 1 格，
// 从 100 项奖励表里取一枚金币，send op134: E1(itemId) E4(GetX()) E4(GetY()) cells。
// 客户端**本地不建任何东西**（不调任何道具/瓦片工厂）。
// 载荷（实机样本 10B）:
//   E1  itemId     金币物品 id（LucciBronze / LucciSilver / LucciGold / LucciPocket*）
//   E4  sourceX    瓦片像素 X = 40*col
//   E4  sourceY    瓦片像素 Y = 40*row+39
//   N × { E1 row, E1 col }   金币落点（客户端在瓦片周围 5×5 里扫空格，count=1）
// 回应必须是 **S→C op 295 (DynamicItemDrop)**，在 BattleSession.OnLucciTileHit 内广播。
// ⚠️ **服务端不能把它翻成 S→C op 134 回传**：S→C 空间的 134 是另一个包（UI 序列/弹窗），
// 回声只会让所有客户端弹一次莫名的界面。更不能按「炮台开火」翻译成 op 139。
//
// 宽松校验（布局不符 IsWellFormed=false，只消费不下发）：
// itemId 非 0、像素 0..799（40*14=560、40*12+39=519，留余量）、
// 格子 0..14（精确棋盘边界由 MapTemplate.ContainsCell 那套另行约束）。
public sealed record LucciTileHitRequest(
    bool IsWellFormed,
    int ItemId,
    int SourceX,
    int SourceY,
    IReadOnlyList<(int Row, int Col)> Cells,
    int RestLength) : IInboundPacket<LucciTileHitRequest>
{
    // 瓦片所在行（像素 → 格，SetPos 的 y 带 +39 偏移）。
    public int TileRow => Math.Max(SourceY - 39, 0) / 40;

    // 瓦片所在列。
    public int TileCol => SourceX / 40;

    public static LucciTileHitRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < 9)
        {
            return new LucciTileHitRequest(false, 0, 0, 0, [], reader.Remaining);
        }

        var itemId = reader.ReadByte();
        if (itemId == 0)
        {
            return new LucciTileHitRequest(false, itemId, 0, 0, [], reader.Remaining);
        }

        var sourceX = reader.ReadInt32();
        var sourceY = reader.ReadInt32();
        if (sourceX is < 0 or > 799 || sourceY is < 0 or > 799)
        {
            return new LucciTileHitRequest(
                false, itemId, sourceX, sourceY, [], reader.Remaining);
        }

        var rest = reader.Remaining;
        if (rest % 2 != 0)
        {
            return new LucciTileHitRequest(
                false, itemId, sourceX, sourceY, [], rest);
        }

        var cells = new List<(int Row, int Col)>(rest / 2);
        for (var i = 0; i < rest / 2; i++)
        {
            cells.Add((reader.ReadByte(), reader.ReadByte()));
        }

        if (cells.Any(cell => cell.Row is < 0 or > 14 || cell.Col is < 0 or > 14))
        {
            return new LucciTileHitRequest(
                false, itemId, sourceX, sourceY, cells, reader.Remaining);
        }

        return new LucciTileHitRequest(
            true, itemId, sourceX, sourceY, cells, reader.Remaining);
    }
}

public sealed class LucciTileHitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<LucciTileHitRequest>
{
    public void Handle(ClientSession session, LucciTileHitRequest request)
    {
        _ = game;
        if (!request.IsWellFormed)
        {
            logger?.LogWarning(
                "[LucciTileHitReq] op 134 包体不符 (剩余 {RestLength}B), 只消费不下发",
                request.RestLength);
            return;
        }

        var room = BattleHandlerSupport.RoomOf(session);
        var battle = room?.Battle;
        if (room is null || battle is null)
        {
            return;
        }

        var slotIndex = BattleHandlerSupport.SlotIndexOf(room, session);
        if (slotIndex < 0)
        {
            return;
        }

        if (!BattleHandlerSupport.IsChief(room, slotIndex))
        {
            logger?.LogWarning(
                "[LucciTileHitReq] 非地图脚本控制权的槽位 {SlotIndex} 上报金币, 忽略", slotIndex);
            return;
        }

        logger?.LogDebug(
            "[LucciTileHitReq] slot={SlotIndex} lucciItem={ItemId} " +
            "tile=({TileRow},{TileCol}) px=({SourceX},{SourceY}) cells={Cells}",
            slotIndex, request.ItemId, request.TileRow, request.TileCol,
            request.SourceX, request.SourceY,
            AuditLog.List(request.Cells.Select(cell => $"({cell.Row}, {cell.Col})")));

        battle.OnLucciTileHit(
            session, room.ActiveMapId, request.ItemId,
            request.SourceX, request.SourceY, request.Cells);
    }
}
