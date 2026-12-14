using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S (EN op 121 / 0x79) —— 局内「发射飞镖 (CGODart / Item/ThrownDart)」上报请求。
//
// 逆向结论 (CA.exe, Locale=EN / v18):
//   * 全 .text 唯一发包点 0x00539CC2: 依次写 E1(常量 0) + E2 + E2 + E1 + E2 = 8B,
//     数据取自 CGameMsgCache 待确认队列 (200ms 冷却) —— 本包无需服务端回应。
//   * 唯一入队点 0x00465EC8 (发射飞镖): 本地创建 CGODart 并沿朝向逐格 trace 后入队。
//   * 载荷 8B = E1(reserved) E2(startPixelX) E2(startPixelY) E1(direction) E2(rangePx)
//     - reserved     : 客户端写死 0, 暂作保留/子类型栏
//     - startPixelX  : 40 * 角色所在格
//     - startPixelY  : 40 * (角色所在格 + 1), +1 格是飞镖精灵的渲染偏移
//     - direction    : bomber 朝向
//     - rangePx      : 射程像素, /40 即飞镖飞过的格数
//   * ⚠️ 本包**不含水泡/命中目标坐标, 也不含发射者槽位**。命中对象由同一次发射的
//     C→S op 108 上报; 撞墙/越界则只有本包。
//   * ⚠️ EN 局内 S→C 分发器没有 121 分支, 不要回 op 121。
//   * 当前实现只解析 + 调试输出 (空消费): 不回包、不广播、不改 Room 状态。
// 宽容语义：包体不足 8B 静默丢弃，尾随字节忽略。
public sealed record ThrowDartRequest(
    bool IsWellFormed,
    int Reserved,
    int StartPixelX,
    int StartPixelY,
    int Direction,
    int RangePx,
    int RestLength) : IInboundPacket<ThrowDartRequest>
{
    public const int PayloadLength = 8;

    // 一格 = 40px；Y 起点带 +1 格渲染偏移, 反推回角色所在格。
    public const int CellPx = 40;

    public int StartGridX => StartPixelX / CellPx;
    public int StartGridY => StartPixelY / CellPx - 1;
    public int RangeGrids => RangePx / CellPx;

    public static ThrowDartRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining < PayloadLength)
        {
            return new ThrowDartRequest(false, 0, 0, 0, 0, 0, reader.Remaining);
        }

        var reserved = reader.ReadByte();
        var startPixelX = reader.ReadUInt16();
        var startPixelY = reader.ReadUInt16();
        var direction = reader.ReadByte();
        var rangePx = reader.ReadUInt16();
        return new ThrowDartRequest(
            true, reserved, startPixelX, startPixelY, direction, rangePx, reader.Remaining);
    }
}

public sealed class ThrowDartHandler(GameContext game, ILogger? logger = null)
    : IPacketHandler<ThrowDartRequest>
{
    public void Handle(ClientSession session, ThrowDartRequest request)
    {
        _ = session;
        if (!request.IsWellFormed)
        {
            return;
        }

        if (game.Config.DebugMode)
        {
            logger?.LogDebug(
                "[op121] dart: reserved={Reserved} start=({StartPixelX},{StartPixelY})px " +
                "~grid({StartGridX},{StartGridY}) dir={Direction} range={RangePx}px/{RangeGrids}grid",
                request.Reserved, request.StartPixelX, request.StartPixelY,
                request.StartGridX, request.StartGridY, request.Direction,
                request.RangePx, request.RangeGrids);
        }

        // 空消费: 不回包、不广播、不改 Room 状态。
    }
}
