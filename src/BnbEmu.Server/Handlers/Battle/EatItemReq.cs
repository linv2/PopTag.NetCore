using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Battle;

// C→S EatItemReq (EN op 110 / 0x6E, CA.exe 0x00539B63)
// 玩家或 AI 踩到地面道具时发送:
//   E1 slotId   (0..7)
//   E1 gridX    (0..14)
//   E1 gridY    (0..12)
//   E2 itemSeq  (地图道具实例唯一序号, 用于 CGameMsgCache::0x00539313 匹配出队)
//   E1 itemType (道具类型 ID, 如 0=水泡, 1=溜冰鞋, 2=药水, 7=红魔鬼, 25/41/76=金币袋等)
//   E4 arg1 / E4 arg2 / E4 arg3 (均为 0，语义未钉死)
//   Str extra   (空串 E2(0))
// 服务端必须广播 S→C op 143 EatItemResult (CA.exe 0x0054BE87), 客户端才真正拾取道具并应用属性
// （广播在 BattleSession.EatGroundItem 内完成）。
// 字段无条件读取：截断包与原版一致抛协议异常，不宽容。
public sealed record EatItemRequest(
    int SlotId,
    int GridX,
    int GridY,
    int ItemSeq,
    int ItemType,
    int Arg1,
    int Arg2,
    int Arg3,
    string Extra) : IInboundPacket<EatItemRequest>
{
    public static EatItemRequest Parse(ref PacketReader reader) => new(
        reader.ReadByte(),
        reader.ReadByte(),
        reader.ReadByte(),
        reader.ReadUInt16(),
        reader.ReadByte(),
        reader.ReadInt32(),
        reader.ReadInt32(),
        reader.ReadInt32(),
        reader.ReadString());
}

public sealed class EatItemHandler(GameContext game) : IPacketHandler<EatItemRequest>
{
    public void Handle(ClientSession session, EatItemRequest request)
    {
        _ = game;
        BattleHandlerSupport.BattleOf(session)?.EatGroundItem(
            request.SlotId, request.GridX, request.GridY, request.ItemSeq, request.ItemType);
    }
}
