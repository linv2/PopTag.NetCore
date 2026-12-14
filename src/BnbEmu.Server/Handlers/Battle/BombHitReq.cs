using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S (EN op 108 / 0x6C) —— 局内「对象命中 / 延时事件」上报请求。
//
// 逆向结论 (CA.exe, Locale=EN / v18):
//   * EN 客户端全部 5 个 C→S 108 发包点共用同一 6B 结构 (CSendPacket_CtorWithOp(v, 108)):
//       0x00465EC8 飞镖命中: delay = 1200*射程px/1000 - 2*ping, 命中格 = 射线 trace 到的那一格
//       0x0046D546 C2S_Op108_And_Op154_Action1: delay 恒 0, 同函数还发 op154 action=1
//       0x0046DE5B 通用上报: 参数 (对象, delayMs), 坐标取对象 +156/+168
//       0x0054CABA 碰撞/推挤路径: delay=300
//       0x0046DFAD 起的水泡命中路径: delay=0, 发完随即 sub_565E9F 本地引爆炸弹
//     字段宽度用 op126 DestroyBoxReq (3×E1 + 1×E2 = 5B) 交叉验证。
//   * 载荷 6B = E2(targetObjectId) E1(gridX) E1(gridY) E2(delayMs)
//     - targetObjectId = sub_44B67A(obj+144)。对于已确认水泡，它正是 S→C op 139 (sub_45AB56)
//       回填进 bomb+144 的 bombId（未确认泡为 0xFFFF / -1）。
//     - gridX/gridY = obj+156 / obj+168 的格子坐标, 飞镖路径即命中格 (水泡) 所在格;
//       字段序与 op106/op107 的 (gridX 行 0..12, gridY 列 0..14) 一致。
//     - delayMs = 事件延时; 飞镖路径可按 1200px/s - 2*ping 计算（贴脸飞镖可能钳位成 0）;
//       水泡自身早爆路径（CGOBomb::Update 命中图钉/火焰/发射泡落地邻火）固定传 0。
//   * 实测样本 A7 75 5C 5F A5 09 → objId=540, grid=(6,5), delay=96ms (≈80px = 2 格射程)。
//   * ⚠️ 二次逆向修正:
//     - 飞镖命中**不会**在客户端本地引爆: CGODart 只是本地飞行动画 + 射线命中判定。
//     - 水泡本地早爆发 op 108 (delay=0) 后会本地引爆, 但同时锁住 CBombBag 槽位,
//       必须收到服务端回发的 S→C op138 SetBombState(bombId, state=0) 才会解锁。
//       因此无论 delayMs > 0 还是 == 0，都必须给包含发送者在内的全体客户端广播 op138 state=0。
//     - 服务端查找策略: 先按 targetObjectId 精确匹配活跃水泡池,
//       未命中 (如 op139 尚未确认的 0xFFFF 早爆泡) 再按 gridX/gridY 兜底。
//   * 引爆判定与广播全在 BattleSession.OnBombHit: 未匹配到水泡 / 重复上报会被跳过,
//     本 handler 只负责解析并转发参数, 不直接发包。
// 宽容语义：包体不足 6B 静默丢弃（IsWellFormed=false），尾随字节忽略。
public sealed record BombHitRequest(
    bool IsWellFormed, int TargetObjectId, int GridX, int GridY, int DelayMs, int RestLength)
    : IInboundPacket<BombHitRequest>
{
    // 固定载荷长度：E2 + E1 + E1 + E2。
    public const int PayloadLength = 6;

    public static BombHitRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new BombHitRequest(false, 0, 0, 0, 0, reader.Remaining);
        }

        var targetObjectId = reader.ReadUInt16();
        var gridX = reader.ReadByte();
        var gridY = reader.ReadByte();
        var delayMs = reader.ReadUInt16();
        return new BombHitRequest(
            true, targetObjectId, gridX, gridY, delayMs, reader.Remaining);
    }
}

public sealed class BombHitHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<BombHitRequest>
{
    public void Handle(ClientSession session, BombHitRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        if (game.Config.DebugMode)
        {
            // 仅飞镖命中路径成立: 飞镖速度 1200px/s, 40px = 1 格。
            var estimatedRangePx = request.DelayMs * 1000 / 1200;
            logger?.LogDebug(
                "[op108] hit: objId={TargetObjectId} grid=({GridX},{GridY}) delay={DelayMs}ms " +
                "~range={RangePx}px/{RangeGrids}grid",
                request.TargetObjectId, request.GridX, request.GridY, request.DelayMs,
                estimatedRangePx, estimatedRangePx / 40);
        }

        // 命中水泡 → BattleSession 延时 delayMs 广播 S→C op138 state=0 引爆 (含发射者本人);
        // 未匹配到 / 重复上报 → 内部跳过。优先按 objId 匹配，0xFFFF 等未命中场景按坐标兜底。
        BattleHandlerSupport.BattleOf(session)?.OnBombHit(
            request.TargetObjectId, request.GridX, request.GridY, request.DelayMs);
    }
}
