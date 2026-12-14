using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// 局内角色/AI 放置水泡请求 (C→S op 106)
// 逆向定位: CA.exe 0x006375A1 / 0x00534CCA -> CBombBag::0x0044C056
//           -> CGameMsgCache::0x005391AB -> 0x00539A4B (push 0x6a)
// 触发机制: 角色 (玩家 Slot 0 或 AI Slot 1~7) 放置水泡时，先在本地分配待确认水泡并
// 生成 bombToken (普通模式 slotId + 10*k，怪物模式步长 223)，随后发出本包。
// 载荷结构:
// 定长部分 (11B) = E2(contextSlot) E1(slotId) E4(bombToken)
//                   E1(originGridX) E1(originGridY) E1(isSquareExplosion) E1(bombFlags)
//   · contextSlot   : 客户端 CGameContext 在 CGameStage 里的槽号 (普通对局 0)。op 139 开头
//                     用 sub_532BC3(ctx) 校验, 不符整包丢弃, 所以必须原样回显。
//   · bombToken     : 客户端待确认水泡令牌 (slotId + stride*k)
//   · originGridX/Y : 发射者(角色)所在格, 坦克炮泡这里是炮口而非落点
//   · isSquareExplosion : 客户端保留栏
//   · bombFlags     : 低 4 位 = 威力; 0x80 / 0x40 / 0x20 是按队列状态置位的特性位
// 变长部分 (bombFlags & 0x20, 即发射型/坦克水泡, +5B → 16B):
//   E1(landingGridX) E1(landingGridY) E1(launchDirection) E2(flightRange)
//   · 前 3 个 E1 是格子落点与方向, S→C op 139 必须原样补回,
//     否则客户端会把 bombId 的字节当成落点, 水泡被画到屏幕外。
//   · flightRange 只上报、客户端在 op 139 不读, 无需回显。
//
// 服务端处理:
//   1) 用落点格 (无扩展时退回发射格) 调用 BattleSession.AddBomb 注册水泡 2.8s 倒计时;
//      遥控泡 (bombFlags & 0x40) 挂起引信不自动炸，只等手动引爆。
//      重复 op 106/0x40（该槽已有未引爆遥控泡）即手动引爆信号：调 DetonateRemoteBomb，
//      不放新泡、不回 op 139（客户端第二次按键就是重发 op 106/0x40，无专用引爆包）。
//   2) 回显 S→C op 139 (SetBomberEvent)，原样带回 bombToken / bombFlags / 落点扩展
//      及服务端分配的 bombId，客户端匹配 bombToken 后将 bombId 写入水泡对象。
//   3) ⚠️ 发射型水泡需要延时补一包 S→C op 138 SetBombState(bombId, state=1)「落地激活」,
//      由 BattleSession 延时下发; 不改引信到期时刻，2.8s 仍从收到 op106 起算。
// 宽容语义：包体不足 11B 静默丢弃；标志声明了落点扩展但字节不足时退回发射点
// （回显包仍按 bombFlags 补 3B，保证客户端读序对齐）；尾随字节忽略。
// server = CGameSession::OnSetBomberEvent
public sealed record SetBomberEventRequest(
    bool IsWellFormed,
    int ContextSlot,
    int SlotId,
    int BombToken,
    int OriginGridX,
    int OriginGridY,
    int IsSquareExplosion,
    int BombFlags,
    bool HasLandingData,
    int LandingGridX,
    int LandingGridY,
    int LaunchDirection,
    int FlightRange,
    int RestLength) : IInboundPacket<SetBomberEventRequest>
{
    public const int PayloadLength = 11;

    // 遥控泡标志位（bombFlags & 0x40）。
    public const int BombFlagRemote = 0x40;

    public bool IsLaunchedBomb => (BombFlags & BombFlag.Launched) != 0;
    public bool IsRemoteBomb => (BombFlags & BombFlagRemote) != 0;

    // 威力取 bombFlags 低 4 位，至少 1。
    public int Power => Math.Max(BombFlags & 0x0F, 1);

    // 敏感字段脱敏：bombToken 不进日志/ToString（与原版审计日志 <redacted> 一致）。
    public override string ToString() =>
        $"SetBomberEventRequest {{ SlotId = {SlotId}, Origin = ({OriginGridX},{OriginGridY}), " +
        $"BombFlags = 0x{BombFlags:X}, Landing = ({LandingGridX},{LandingGridY}) }}";

    public static SetBomberEventRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new SetBomberEventRequest(
                false, 0, 0, 0, 0, 0, 0, 0, false, 0, 0, 0, 0, reader.Remaining);
        }

        var contextSlot = reader.ReadUInt16();
        var slotId = reader.ReadByte();
        var bombToken = reader.ReadInt32();
        var originGridX = reader.ReadByte();
        var originGridY = reader.ReadByte();
        var isSquareExplosion = reader.ReadByte();
        var bombFlags = reader.ReadByte();

        var isLaunchedBomb = (bombFlags & BombFlag.Launched) != 0;
        // 残包防御: 标志声明了扩展但字节不足时退回发射点, 不能越界读导致断线。
        var hasLandingData = isLaunchedBomb && reader.Remaining >= 5;
        var landingGridX = hasLandingData ? reader.ReadByte() : originGridX;
        var landingGridY = hasLandingData ? reader.ReadByte() : originGridY;
        var launchDirection = hasLandingData ? reader.ReadByte() : 0;
        var flightRange = hasLandingData ? reader.ReadUInt16() : 0;

        return new SetBomberEventRequest(
            true, contextSlot, slotId, bombToken, originGridX, originGridY,
            isSquareExplosion, bombFlags, hasLandingData,
            landingGridX, landingGridY, launchDirection, flightRange, reader.Remaining);
    }
}

public sealed class SetBomberEventHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SetBomberEventRequest>
{
    public void Handle(ClientSession session, SetBomberEventRequest request)
    {
        if (!request.IsWellFormed)
        {
            return;
        }

        var battle = BattleHandlerSupport.BattleOf(session);
        if (battle is null)
        {
            return;
        }

        if (request.SlotId is >= 0 and <= 7)
        {
            battle.UpdateSlotGrid(request.SlotId, request.OriginGridX, request.OriginGridY);
        }

        // 已确认（REA + Ghidra 反编译 CA.exe）：客户端第二次按道具键没有专用引爆包 ——
        // 原样重发 op 106/0x40（bombToken 递增），本地也不引爆。
        // 所以服务端以自身状态区分：该槽已有未引爆遥控泡 → 这次就是引爆信号，
        // 调 DetonateRemoteBomb（广播 op 138 state=0 + 爆炸链路），不再放新泡、不回 op 139。
        // 规则：每槽同一时间最多一颗待引爆遥控泡；多颗时一次触发只炸最早的一颗。
        if (request.IsRemoteBomb && battle.HasPendingRemoteBomb(request.SlotId))
        {
            var detonated = battle.DetonateRemoteBomb(request.SlotId);
            if (game.Config.DebugMode)
            {
                logger?.LogDebug(
                    "[BattleAudit][op106->detonate] slot={SlotId} 重复 0x40 " +
                    "(token=<redacted>) 解释为手动引爆 detonated={Detonated}",
                    request.SlotId, detonated);
            }

            return;
        }

        var bombId = request.IsLaunchedBomb
            ? battle.AddLaunchedBomb(
                request.SlotId, request.OriginGridX, request.OriginGridY,
                request.LandingGridX, request.LandingGridY, request.Power)
            : battle.AddBomb(
                slotId: request.SlotId,
                gridX: request.LandingGridX,
                gridY: request.LandingGridY,
                isSpecial: false,
                broadcastInitialState: false,
                power: request.Power,
                isRemote: request.IsRemoteBomb);

        // op139 落点必须与服务端登记位置一致，不能原样回显客户端上报的未截断落点：
        // 发射射线命中固定钉子格时服务端把泡截停在钉子格，若 op139 仍下发墙边落点，
        // 其他客户端的飞行泡会继续飞向墙边，形成双处爆炸。截断后飞行目标即钉子格，
        // 与 state=0 引爆位置重合。未命中钉子时登记位置就是上报落点，行为不变。
        var registered = request.IsLaunchedBomb && bombId >= 0 ? battle.GetBomb(bombId) : null;
        var effectiveLandingGridX = registered?.GridRow ?? request.LandingGridX;
        var effectiveLandingGridY = registered?.GridCol ?? request.LandingGridY;

        if (bombId < 0)
        {
            logger?.LogWarning(
                "[BattleAudit][op106] 真人放泡登记失败: slot={SlotId} token=<redacted> " +
                "origin=({OriginGridX},{OriginGridY}) landing=({LandingGridX},{LandingGridY}) " +
                "flags=0x{BombFlags:x}",
                request.SlotId, request.OriginGridX, request.OriginGridY,
                request.LandingGridX, request.LandingGridY, request.BombFlags);
        }
        else if (game.Config.DebugMode)
        {
            var launchSuffix = request.IsLaunchedBomb
                ? $" dir={request.LaunchDirection} range={request.FlightRange}"
                : "";
            logger?.LogDebug(
                "[BattleAudit][op106->op139] +{ElapsedMs}ms slot={SlotId} token=<redacted> " +
                "bombId={BombId} origin=({OriginGridX},{OriginGridY}) " +
                "landing=({LandingGridX},{LandingGridY}) " +
                "effectiveLanding=({EffectiveLandingGridX},{EffectiveLandingGridY}) " +
                "power={Power} ctx={ContextSlot} flags=0x{BombFlags:x} " +
                "launched={IsLaunchedBomb} remote={IsRemoteBomb}{LaunchSuffix}",
                battle.ElapsedAuditMs(), request.SlotId, bombId,
                request.OriginGridX, request.OriginGridY,
                request.LandingGridX, request.LandingGridY,
                effectiveLandingGridX, effectiveLandingGridY,
                request.Power, request.ContextSlot, request.BombFlags,
                request.IsLaunchedBomb, request.IsRemoteBomb, launchSuffix);
        }

        var packet = new SetBomberEventPacket(
            SlotId: request.SlotId,
            OriginGridX: request.OriginGridX,
            OriginGridY: request.OriginGridY,
            BombToken: request.BombToken,
            BombId: bombId,
            // 客户端 op 139 会校验这个 context 槽号, 不符整包丢弃。本包必须原样回显；
            // 炮台等没有请求包可回显的消息用对局级 BattleSession.ContextSlot。
            ContextSlot: request.ContextSlot,
            IsSquareExplosion: request.IsSquareExplosion,
            BombFlags: request.BombFlags,
            LandingGridX: effectiveLandingGridX,
            LandingGridY: effectiveLandingGridY,
            LaunchDirection: request.LaunchDirection);
        battle.Broadcast(packet);
    }
}
