using Microsoft.Extensions.Logging;
using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// op112 action 0x40 的单条碰泡记录：gridY/gridX 为水泡所在格，bombId 为水泡编号。
public sealed record BomberActionBombHit(int GridY, int GridX, int BombId);

// 局内角色操作/碰撞交互请求 (C→S op 112 / 0x70)
// 逆向定位:
//   CA.exe 0x0054C8B3 / 0x0054D1F6 / 0x0054EAE2 / 0x00650065 / 0x0054A812
//   客户端在角色移动、使用道具 (Action 0x20)、触碰/踢水泡 (Action 0x40)、
//   以及"只剩一支队伍存活" (Action 0x60) 时发送。
// 基础结构:
//   E1(actionSlot): 高 4 位为 action (0x40 碰/踢水泡, 0x20 道具, 0x60 只剩一队,
//                   0x30/0x70/0x80/0xB0/0xD0 移动与动作)，低 4 位为 slotId
//   E2(posX): 角色像素 X 坐标
//   E2(posY): 角色像素 Y 坐标
// 扩展字段按 action 变体（见 Parse 各分支注释）；未识别 action 只消费基础结构。
//
// ⚠️ Action 0x60 = **对局结束信号**（不是普通动作），详见 BattleSession.OnLastTeamStanding:
//   客户端帧更新每帧统计队伍桶，非空队伍数 == 1 时对每个存活 bomber 发
//   E1(0x60|slot)+E2(x)+E2(y)，然后**每帧重发**直到服务端下发结算包 ——
//   实测杀光 AI 后客户端会连发数百条，且其它局内包全部停摆。
//   所以这里是"玩家赢"的唯一可达信号。
// 宽容语义：包体不足 5B 静默丢弃；扩展字段不足时该变体不解析（字段为 null）；尾随字节忽略。
public sealed record BomberActionRequest(
    bool IsWellFormed,
    int SlotId,
    int Action,
    int PosX,
    int PosY,
    int? PocketUsed,
    int? ItemType,
    int? BagUsed,
    int? DstRow,
    int? DstCol,
    int? Packed,
    int? Param,
    int? Count,
    IReadOnlyList<BomberActionBombHit> Hits,
    int? Id1,
    int? Id2,
    int? TargetSlot,
    int? ItemSeq,
    int RestLength) : IInboundPacket<BomberActionRequest>
{
    public const int PayloadLength = 5;

    // 一格 = 40px（客户端 SetPos 按 40 换算：x = 40*col，y = 40*row+39）。
    public const int CellPx = 40;

    // 棋盘像素上限（列 0..14 / 行 0..12 的右下角）。
    public const int BoardMaxPxX = CellPx * 14 + 39;
    public const int BoardMaxPxY = CellPx * 12 + 39;

    public static BomberActionRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new BomberActionRequest(
                false, 0, 0, 0, 0, null, null, null, null, null, null, null, null,
                [], null, null, null, null, reader.Remaining);
        }

        var actionSlot = reader.ReadByte();
        var slotId = actionSlot & 0x0F;
        var action = actionSlot & 0xF0;
        var posX = reader.ReadUInt16();
        var posY = reader.ReadUInt16();
        // RestLength 记基础结构之后的剩余字节（与原版调试日志口径一致）。
        var restLength = reader.Remaining;

        int? pocketUsed = null;
        int? itemType = null;
        int? bagUsed = null;
        int? dstRow = null;
        int? dstCol = null;
        int? packed = null;
        int? param = null;
        int? count = null;
        var hits = new List<BomberActionBombHit>();
        int? id1 = null;
        int? id2 = null;
        int? targetSlot = null;
        int? itemSeq = null;

        switch (action)
        {
            // 主动道具消耗上报 (CA.exe 0x00461479):
            // E1(slot|0x00) E2(x) E2(y) E1(pocketUsed) E1(itemType) E1(bagUsed)
            // [E4(bagItemSeq) if bagUsed > 0]（原版不读 bagItemSeq，尾随忽略）。
            case 0x00 when reader.Remaining >= 3:
                pocketUsed = reader.ReadByte();
                itemType = reader.ReadByte();
                bagUsed = reader.ReadByte();
                break;

            // 弹簧鞋跳跃落点上报 (CA.exe 0x004660E6):
            // E1(slot|0x80) E2(x) E2(y) E1(dstRow) E1(dstCol) E1((count<<4)|dir)
            case 0x80 when reader.Remaining >= 3:
                dstRow = reader.ReadByte();
                dstCol = reader.ReadByte();
                packed = reader.ReadByte();
                break;

            // 碰到水泡: E1(param) + E1(count) + count × [E1 gridY, E1 gridX, E2 bombId]
            // 实测样本 (AI slot 7)：action 0x40 / slot 7, x=424 y=439, param=0, count=1,
            // gridY=0 gridX=7 bombId=8 ← "AI 7 碰到了 8 号水泡"。
            case 0x40 when reader.Remaining >= 2:
                param = reader.ReadByte();
                count = reader.ReadByte();
                for (var i = 0; i < Math.Clamp(count.Value, 0, 16); i++)
                {
                    if (reader.Remaining >= 4)
                    {
                        hits.Add(new BomberActionBombHit(
                            reader.ReadByte(), reader.ReadByte(), reader.ReadUInt16()));
                    }
                }

                break;

            // 13 字节变体: E1(action|slot) + E2 x + E2 y + E4 + E4（两个 32 位 id，
            // 语义未定，大概率是"道具/攻击目标"的两个令牌）。每个 AI 每局大约只发一次，诊断用。
            case 0x20 when reader.Remaining >= 8:
                id1 = reader.ReadInt32();
                id2 = reader.ReadInt32();
                break;

            // 情侣针（action 45 / CA.exe 0x46271B）：
            // E1(slot|0xB0) E2(targetX) E2(targetY) E1(targetSlot) E2(itemSeq)
            case 0xB0 when reader.Remaining >= 3:
                targetSlot = reader.ReadByte();
                itemSeq = reader.ReadUInt16();
                break;
        }

        return new BomberActionRequest(
            true, slotId, action, posX, posY,
            pocketUsed, itemType, bagUsed, dstRow, dstCol, packed,
            param, count, hits, id1, id2, targetSlot, itemSeq, restLength);
    }
}

public sealed class BomberActionHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BomberActionRequest>
{
    public void Handle(ClientSession session, BomberActionRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        var battle = BattleHandlerSupport.BattleOf(session);
        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op112] slot={SlotId} action=0x{Action:X} x={PosX} y={PosY} 剩余={RestLength}B",
                request.SlotId, request.Action, request.PosX, request.PosY, request.RestLength);
        }

        // 记下「角色最新格子位置」：按位置作业的调试命令没有别的来源
        // （客户端不为移动单独发包，只有动作类 op112 才带像素坐标；另一处是放泡 op106）。
        // 全 0 的像素坐标不可信（部分变体会带空坐标），跳过，免得把角色当成站在左上角。
        if (request.PosX is >= 0 and <= BomberActionRequest.BoardMaxPxX
            && request.PosY is >= 0 and <= BomberActionRequest.BoardMaxPxY
            && (request.PosX | request.PosY) != 0)
        {
            battle?.UpdateSlotGrid(
                request.SlotId,
                request.PosY / BomberActionRequest.CellPx,
                request.PosX / BomberActionRequest.CellPx);
        }

        switch (request.Action)
        {
            case 0x00 when request.ItemType is { } itemType:
            {
                var spec = BattleAttrCatalog.ItemSpec(itemType);
                if (spec is not null && (request.PocketUsed > 0 || request.BagUsed > 0))
                {
                    switch (spec.Action)
                    {
                        // 针（自救）：action 23/46。
                        case 23 or 46:
                            battle?.OnHumanSelfNeedle(request.SlotId);
                            break;
                        // 护盾激活：action 29。
                        case 29:
                            battle?.OnHumanShieldActivated(request.SlotId, itemType);
                            break;
                    }
                }

                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op112] slot={SlotId} action=0x00 itemType={ItemType} " +
                        "pocketUsed={PocketUsed} bagUsed={BagUsed}",
                        request.SlotId, itemType, request.PocketUsed, request.BagUsed);
                }

                break;
            }

            // 骑乘受击下马 (CA.exe 0x0054BE12 -> sub_460A4A)。
            case 0x10:
                battle?.OnHumanDismount(request.SlotId, request.PosX, request.PosY);
                break;

            case 0x80 when request.DstRow is { } dstRow && request.DstCol is { } dstCol:
                battle?.UpdateSlotGrid(request.SlotId, dstRow, dstCol);
                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op112] slot={SlotId} action=0x80 spring dst=({DstRow},{DstCol}) " +
                        "count={Count} dir={Dir}",
                        request.SlotId, dstRow, dstCol,
                        (request.Packed ?? 0) >> 4, (request.Packed ?? 0) & 0x0F);
                }

                break;

            // 护盾受击缩减/闪烁上报 (CA.exe 0x0054C8B3)。
            case 0xA0:
                battle?.OnHumanShieldBroken(request.SlotId);
                break;

            // "只剩一支队伍" 上报 → 结算。slotId 是存活方, 决定玩家胜还是 AI 胜。
            // 客户端每帧重发, BattleSession 内部去重。
            case 0x60:
                battle?.OnLastTeamStanding(request.SlotId);
                break;

            case 0x40 when request.Count is not null:
                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op112] slot={SlotId} 碰到水泡 param={Param} count={Count} {Hits}",
                        request.SlotId, request.Param, request.Count,
                        string.Join(" ", request.Hits.Select(
                            h => $"bomb#{h.BombId}@({h.GridX},{h.GridY})")));
                }

                break;

            case 0x20 when request.Id1 is not null:
                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op112] slot={SlotId} action=0x20 id1={Id1} id2={Id2}",
                        request.SlotId, request.Id1, request.Id2);
                }

                break;

            case 0xB0 when request.TargetSlot is { } targetSlot:
                battle?.RescueBotSlot(targetSlot, request.SlotId, request.PosX, request.PosY);
                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op112] slot={SlotId} action=0xB0 couple-needle " +
                        "target={TargetSlot} itemSeq={ItemSeq}",
                        request.SlotId, targetSlot, request.ItemSeq);
                }

                break;
        }
    }
}
