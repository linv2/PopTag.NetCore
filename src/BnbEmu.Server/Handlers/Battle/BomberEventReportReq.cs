using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// op154 action=4 的单条地面道具生成记录：itemSeq 为道具实例序号，
// gridX/gridY 为行/列（线序先列后行，见 Parse），flag 0=箱子 1=障碍物。
public sealed record BoxItemSpawnEntry(int ItemSeq, int GridY, int GridX, int Flag);

// C→S (op 154 / 0x9A)
// 逆向定位:
//   CA.exe 0x0053DD81 / 0x0053DDD1 / 0x00461399 / 0x0046D5C3 / 0x0046D986 / 0x0046D9F8 / 0x0046DB1D
//   客户端在多种状态下复用 op 154 进行事件/状态上报:
//   1. action = 5 (0x0046DB1D CGOGameBomber::OnDie): 角色死亡上报 (4 字节)
//      E2(slotId) + E2(action = 5)
//   2. action = 4 (0x0053DDD1): 水泡爆炸炸开箱子生成地面道具列表上报 (变长)
//      E2(subType = 0) + E2(action = 4) + E2(slotId) + E2(count)
//      + count * [E2(itemSeq) + E2(gridY) + E2(gridX) + E1(flag)]
//   3. action = 1 (0x0046D5C3 / 0x0053DD81): 炸弹/实体状态同步 (8 字节)
//      E2(slotId) + E2(action = 1) + E4(token)
//   4. action = 2 / 3 (0x0046D986 / 0x0046D9F8): 角色受困(水泡中)/被救状态变更 (4 字节)
//      E2(slotId) + E2(action = 2/3)
//   5. action = 0 (0x0046133A C2S_Op154_Action0): 拾取主动道具放入快捷栏时，
//      上报槽位内原有的旧道具 (8 字节)
//      E2(slotId) + E2(action = 0) + E2(prevItemId, 空为 0xFFFF) + E2(prevCount)
// 宽容语义：包体不足 4B 静默丢弃；action 分支字段无条件读取（截断与原版一致抛协议异常）；
// action=4 条目不足 7B 时停止读后续条目，count 上限 64；尾随字节忽略。
public sealed record BomberEventReportRequest(
    bool IsWellFormed,
    int First,
    int Action,
    int? SlotId,
    int? Count,
    IReadOnlyList<BoxItemSpawnEntry> Entries,
    int? Token,
    int? PrevItemId,
    int? PrevCount,
    int? Arg1,
    int? Arg2,
    int RestLength) : IInboundPacket<BomberEventReportRequest>
{
    public const int PayloadLength = 4;

    public static BomberEventReportRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new BomberEventReportRequest(
                false, 0, 0, null, null, [], null, null, null, null, null, reader.Remaining);
        }

        var first = reader.ReadUInt16();
        var action = reader.ReadUInt16();
        // RestLength 记头部之后的剩余字节（与原版调试日志口径一致）。
        var restLength = reader.Remaining;

        int? slotId = null;
        int? count = null;
        var entries = new List<BoxItemSpawnEntry>();
        int? token = null;
        int? prevItemId = null;
        int? prevCount = null;
        int? arg1 = null;
        int? arg2 = null;

        switch (action)
        {
            case 4:
                slotId = reader.ReadUInt16();
                count = reader.ReadUInt16();
                for (var i = 0; i < Math.Clamp(count.Value, 0, 64); i++)
                {
                    if (reader.Remaining < 7)
                    {
                        continue;
                    }

                    entries.Add(new BoxItemSpawnEntry(
                        reader.ReadUInt16(),   // itemSeq
                        reader.ReadUInt16(),   // gridY (col)
                        reader.ReadUInt16(),   // gridX (row)
                        reader.ReadByte()));   // flag: 0 = box, 1 = obstacle
                }

                break;

            case 1:
                token = reader.ReadInt32();
                break;

            case 0:
                prevItemId = reader.ReadUInt16();
                prevCount = reader.ReadUInt16();
                break;

            case 5:
            case 2:
            case 3:
                break;

            default:
                // 防御式读取剩余字段，防止未预期的变体引发越界断线。
                if (reader.Remaining >= 4)
                {
                    arg1 = reader.ReadUInt16();
                    arg2 = reader.ReadUInt16();
                }

                break;
        }

        return new BomberEventReportRequest(
            true, first, action, slotId, count, entries,
            token, prevItemId, prevCount, arg1, arg2, restLength);
    }
}

public sealed class BomberEventReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BomberEventReportRequest>
{
    public void Handle(ClientSession session, BomberEventReportRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        // 诊断用: 阵亡音效 / 被困音效都依赖这里的 action（见 docs/agents-notes-battle.md）。
        // 目前实战只见过 1 / 4 / 0; 2(被困) 3(被救) 5(阵亡) 对 AI 一律不发, 打日志便于验证。
        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op154] slot={First} action={Action} 剩余={RestLength}B",
                request.First, request.Action, request.RestLength);
        }

        var battle = BattleHandlerSupport.BattleOf(session);
        switch (request.Action)
        {
            // 角色死亡上报: first 为 slotId。
            case 5:
                battle?.OnBomberDie(request.First);
                break;

            case 4:
            {
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var entry in request.Entries)
                {
                    battle?.OnBoxItemSpawnEntry(
                        entry.ItemSeq, entry.GridX, entry.GridY, entry.Flag, nowMs);
                }

                break;
            }

            case 1:
                // 炸弹/实体状态同步 token，原版只解码不处理。
                break;

            // 真人受困状态同步，供服务端 Bot 感知（救队友 / 补刀敌人）；不会为 AI 发。
            case 2:
                battle?.OnHumanTrappedReport(request.First);
                break;

            // 真人脱困/被救状态同步；不会为 AI 发。
            case 3:
                battle?.OnHumanRescuedReport(request.First);
                break;

            case 0:
                // 0x0046133A: 客户端拾取主动道具覆盖快捷栏时，上报槽位里原本持有的
                // 旧道具 ID 与剩余数量（空槽时 prevItemId=0xFFFF, prevCount=0）。
                if (game.Config.DebugMode)
                {
                    logger?.LogDebug(
                        "[op154] slot={First} action=0 prevItem={PrevItemId} prevCount={PrevCount}",
                        request.First, request.PrevItemId, request.PrevCount);
                }

                break;
        }
    }
}
