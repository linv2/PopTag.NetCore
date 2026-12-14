using Microsoft.Extensions.Logging;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// ============================================================================
// C→S op 132 AirplaneDropReq —— 局内「飞机飞过、往某几格投道具」
// ============================================================================
// 逆向结论 (CA.exe, Locale=EN / v18), 发包点唯一:
//   CGameStage_StepTicks 每帧调飞机调度器 sub_551626（时间轴来自 S→C op 175），
//   到点且 1/8 概率命中时 sub_54FFC6 挑格子挑道具 + 发**本包**：
//     1. 枚举候选落点（行 2..rows-1 的空格），按行分桶随机挑一行，一次**最多 2 件**；
//     2. 每件从 op 175 建立的 100 槽道具池里抽一件；抽到 -1 立即中止；
//     3. 组包发送, 然后**什么都不做** —— 本地既不生成道具也没有待确认队列；
//        真正的落地是服务端把每件写成一条 S→C op 172 条目后由客户端自己飞过去抛下来。
// 载荷:
//   E2 sessionA   = CGameContext 在 CGameStage 里的槽号(本项目 0/1/2)
//   E2 themeId    = 会话字段(与 op 172 的 themeId 同源)
//   E1 count      条目数(实测 1..2)
//     count × [E1 itemType, E1 row, E1 col]     ← 注意线序是 **item → 行 → 列**
// 服务端**必须**把每件落成一条 S→C op 172 条目并整房广播: 客户端本地没有道具实例,
// 不回包=屏幕上一个东西都不出现（在 BattleSession.OnAirplaneDrop 内完成）。
//
// 校验口径（布局不符 IsWellFormed=false，调用方只消费不下发，绝不因坏包断线）：
// - count 按真端同一处上限取 1..3（实测 1..2，留 1 件余量给不同地图版本）；
// - 条目必须恰好 3*count 字节，多出来的一律当畸形包丢弃（不能猜着读，字段会错位）；
// - 具体格子/道具合法性由 BattleSession.OnAirplaneDrop 按本局棋盘判定。
public sealed record AirplaneDropRequest(
    bool IsWellFormed,
    int SessionA,
    int ThemeId,
    IReadOnlyList<AirplaneDropTarget> Targets,
    int RestLength) : IInboundPacket<AirplaneDropRequest>
{
    public static AirplaneDropRequest Parse(ref PacketReader reader)
    {
        var totalLength = reader.Remaining;
        if (totalLength < 5)
        {
            return new AirplaneDropRequest(false, 0, 0, [], totalLength);
        }

        var sessionA = reader.ReadUInt16();
        var themeId = reader.ReadUInt16();
        var count = reader.ReadByte();
        if (count is < 1 or > 3 || reader.Remaining != count * 3)
        {
            return new AirplaneDropRequest(false, sessionA, themeId, [], reader.Remaining);
        }

        var targets = new List<AirplaneDropTarget>(count);
        for (var i = 0; i < count; i++)
        {
            targets.Add(new AirplaneDropTarget(
                reader.ReadByte(), reader.ReadByte(), reader.ReadByte()));
        }

        return new AirplaneDropRequest(true, sessionA, themeId, targets, reader.Remaining);
    }
}

public sealed class AirplaneDropHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<AirplaneDropRequest>
{
    public void Handle(ClientSession session, AirplaneDropRequest request)
    {
        if (!request.IsWellFormed)
        {
            logger?.LogWarning(
                "[op132] 飞机空投包体不符 (剩余 {RestLength}B), 只消费不下发", request.RestLength);
            return;
        }

        var battle = BattleHandlerSupport.BattleOf(session);
        if (battle is null)
        {
            return;
        }

        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op132] 飞机空投 session={SessionA} themeId={ThemeId} targets={Targets}",
                request.SessionA, request.ThemeId,
                string.Join(", ", request.Targets.Select(
                    t => $"{t.ItemType}@({t.Row},{t.Col})")));
        }

        battle.OnAirplaneDrop(session, request.SessionA, request.ThemeId, request.Targets);
    }
}
