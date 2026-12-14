using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// ============================================================================
// C→S op 149: 局内同步异常上报
// ============================================================================
// 逆向结论 (reference/CA.exe.c)：
//   全客户端仅 3 处构造 CSendPacket(149)，共 8 条触发路径，全部用于上报
//   「服务端下发的 S→C 局内包与客户端本地状态不一致 / 越界 / 找不到目标对象」：
//   errorCode 0 = GameStart 空槽 / CBombBag 泡池满或 token 未匹配
//     ⚠️ 旧版因 S136 回放固定 8 槽 occupied=1，单人房会连发 7 次本包，
//        被误当成「棋盘加载就绪回执」；当前 S136 已按真实名册精确编码，
//        正常开局不会再触发此包，严禁把任何开局/怪控逻辑挂在这里！
//   errorCode 1 = S139 SetBomberEvent 槽位越界
//   errorCode 2 = S142 MovableBoxMove 推箱校验失败
//   errorCode 3 = S143 EatItemResult 道具校验失败
//   errorCode 4 = S144 EatObstacleResult 目标格为空
//   errorCode 10 = 本地玩家槽位索引映射与槽位号不一致
// 载荷结构（固定 10 字节）：
//   E1 slotId    : 异常槽位（有符号字节；-1 / 0xFF 表示无特定槽位，取本机玩家）
//   E4 userId    : slotId == -1 时为本机玩家 userId，否则为该槽位玩家 userId
//   E1 errorCode : 异常码（0 / 1 / 2 / 3 / 4 / 10）
//   E4 param     : 附加参数（全客户端调用点当前均填 -1）
// 宽容语义：包体不足 10B 静默丢弃，尾随字节忽略。
public sealed record SyncErrorReportRequest(
    bool IsWellFormed, int SlotId, int UserId, int ErrorCode, int Param, int RestLength)
    : IInboundPacket<SyncErrorReportRequest>
{
    public const int PayloadLength = 10;

    public static SyncErrorReportRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new SyncErrorReportRequest(false, 0, 0, 0, 0, reader.Remaining);
        }

        // slotId 是有符号字节（-1 表示无特定槽位）。
        var slotId = (sbyte)reader.ReadByte();
        var userId = reader.ReadInt32();
        var errorCode = reader.ReadByte();
        var param = reader.ReadInt32();
        return new SyncErrorReportRequest(
            true, slotId, userId, errorCode, param, reader.Remaining);
    }
}

public sealed class SyncErrorReportHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<SyncErrorReportRequest>
{
    public void Handle(ClientSession session, SyncErrorReportRequest request)
    {
        _ = game;
        _ = session;
        if (!request.IsWellFormed)
        {
            return;
        }

        // 仅作同步异常审计记录，暂不做回滚或惩罚处理。
        logger?.LogWarning(
            "[BattleAudit][op149] 局内同步异常: slot={SlotId} userId={UserId} " +
            "errorCode={ErrorCode}({Description}) param={Param}",
            request.SlotId, request.UserId, request.ErrorCode,
            DescribeSyncError(request.ErrorCode), request.Param);
    }

    private static string DescribeSyncError(int errorCode) => errorCode switch
    {
        0 => "GameStart空槽/CBombBag泡池满或token未匹配",
        1 => "S139_SetBomberEvent槽位越界",
        2 => "S142_MovableBoxMove推箱校验失败",
        3 => "S143_EatItemResult道具校验失败",
        4 => "S144_EatObstacleResult目标格为空",
        10 => "本地玩家槽位映射不一致",
        _ => "未知异常",
    };
}
