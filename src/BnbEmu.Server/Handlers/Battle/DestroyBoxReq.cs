using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S DestroyBoxReq (EN op 126 / 0x7E, CA.exe 0x0054CE36)
// 水泡炸毁可破坏方块时由客户端上报 (5 字节):
//   E1 gridX (row) / E1 gridY (col) / E1 slotId / E2 nextBoxState (0xFFFF 表示完全炸毁)
// 客户端在 0x00476F31 / 0x0047739B 内已完成本地消块与爆出隐藏道具 (0x00471F4B)；
// 服务端同步清除该格障碍状态，供服务端 Bot 感知可通行通道。
// 字段无条件读取：截断包与原版一致抛协议异常，不宽容。
public sealed record DestroyBoxRequest(int GridX, int GridY, int SlotId, int NextBoxState)
    : IInboundPacket<DestroyBoxRequest>
{
    // nextBoxState 的「完全炸毁」哨兵值（原版 -1 即 0xFFFF，E2 读出恒为无符号）。
    public const int FullyDestroyed = 0xFFFF;

    public static DestroyBoxRequest Parse(ref PacketReader reader) =>
        new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadUInt16());
}

public sealed class DestroyBoxHandler(GameContext game) : IPacketHandler<DestroyBoxRequest>
{
    public void Handle(ClientSession session, DestroyBoxRequest request)
    {
        _ = game;
        if (request.NextBoxState == DestroyBoxRequest.FullyDestroyed)
        {
            BattleHandlerSupport.BattleOf(session)?.OnBoxDestroyed(request.GridX, request.GridY);
        }
    }
}
