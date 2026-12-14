using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S (EN op 107 / 0x6B) —— 局内「水泡移动（抛掷/踢出）」上报请求。
//
// 逆向结论 (CA.exe, Locale=EN / v18, 复现脚本 tools/rev_op107.py, 2026-11-09 定案):
//   * 发包点全 .text 唯一: 0x00539DF6, 由 CGameMsgCache::OnTick 每帧 flush,
//     与 op 109 推箱子同一套「待确认队列 + 每帧 flush」机制。
//   * 载荷 9B = E1((kind<<4)|slot) E2(bombId) E1(fromX) E1(fromY) E1(toX) E1(toY) E2(ms)
//     - kind 4..7 = 踢出/滑行 (kind = 朝向+4, ms 写死 1000)
//     - kind 0..3 = 触碰推行/抛掷 (ms 由 trace 给出)
//     - bombId = op 139 里回填的 bomb->m_nBombId = 我们的 bombToken
//     - 坐标序 = (gridX 行 0..12, gridY 列 0..14), 与 op 141 / op 106 同一字段序
//   * 客户端发包链只做 trace + 入队, **没有本地位移预测**; 水泡位移的唯一驱动是
//     S→C op 141 (BombIgnite) 的 action=kind 分支，不回 op 141 水泡纹丝不动。
//   * 回显载荷 = 本包 9B 去掉末尾 E2(ms) 的前 7 字节原样, 广播给所有人含踢泡者本人
//     （在 BattleSession.OnBombMove 内完成）。
//   * ⚠️ 不要回 op 107: EN 局内 S→C 分发器没有 0x6B 分支, 回显会被静默丢弃。
// 宽容语义：包体不足 9B 静默丢弃，尾随字节忽略。
public sealed record BombKickThrowRequest(
    bool IsWellFormed,
    int SlotId,
    int Kind,
    int BombId,
    int FromX,
    int FromY,
    int ToX,
    int ToY,
    int MoveDurationMs,
    int RestLength) : IInboundPacket<BombKickThrowRequest>
{
    public const int PayloadLength = 9;

    public static BombKickThrowRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new BombKickThrowRequest(false, 0, 0, 0, 0, 0, 0, 0, 0, reader.Remaining);
        }

        var kindSlot = reader.ReadByte();
        var bombId = reader.ReadUInt16();
        var fromX = reader.ReadByte();
        var fromY = reader.ReadByte();
        var toX = reader.ReadByte();
        var toY = reader.ReadByte();
        var moveDurationMs = reader.ReadUInt16();
        return new BombKickThrowRequest(
            true, kindSlot & 0x0F, kindSlot >> 4, bombId,
            fromX, fromY, toX, toY, moveDurationMs, reader.Remaining);
    }
}

public sealed class BombKickThrowHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BombKickThrowRequest>
{
    public void Handle(ClientSession session, BombKickThrowRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op107] kind={Kind} slot={SlotId} bomb={BombId} " +
                "({FromX},{FromY})->({ToX},{ToY}) {MoveDurationMs}ms",
                request.Kind, request.SlotId, request.BombId,
                request.FromX, request.FromY, request.ToX, request.ToY, request.MoveDurationMs);
        }

        BattleHandlerSupport.BattleOf(session)?.OnBombMove(
            request.SlotId, request.Kind, request.BombId,
            request.FromX, request.FromY, request.ToX, request.ToY, request.MoveDurationMs);
    }
}
