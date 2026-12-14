using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 273：玩家换装/装备穿戴变更同步。包体 = E1(action) + E1(playerIndex)
// + E2(modifiedCount，后补写) + modifiedCount×[E1(equipSlot) + E4(itemId)]
// + 可选尾部 E1(在线玩家数) + E1(1)（action=2 商城购买回执没有尾部，按剩余字节解析）。
// action：0 房间/全局按钮、1 商城选角、2 商城购买回执、3 个人资料卡关闭、5 背包穿脱、6 头像变更。
// equipSlot=0xFF 表示物品只在背包里、没有装备槽；其余是复合槽位 = 24×装备大类 + 子槽位
// （装扮背景大类 9 → 216~239，不是 0xFF；旧实现用上限 200 卡它会把背景误判成背包物品）。
// 包体不足 2B 忽略；条目按实际可读字节解析（历史坑：无条件读尾部会在 action=2 包越界）。
public sealed record ChangeEquipRequest(
    int PayloadLength,
    int Action,
    int PlayerIndex,
    IReadOnlyList<EquipChangeEntry> Items,
    IReadOnlyList<int> Tail) : IInboundPacket<ChangeEquipRequest>
{
    // 一条装备变更记录的线上长度：E1(slot) + E4(itemId)。
    private const int EquipItemLength = 5;

    public static ChangeEquipRequest Parse(ref PacketReader reader)
    {
        var total = reader.Remaining;
        if (total < 2)
        {
            return new ChangeEquipRequest(total, -1, -1, [], []);
        }

        var action = reader.ReadByte();
        var playerIndex = reader.ReadByte();
        var count = reader.Remaining >= 2 ? reader.ReadUInt16() : 0;

        var items = new List<EquipChangeEntry>(Math.Min(count, 64));
        while (items.Count < count && reader.Remaining >= EquipItemLength)
        {
            var equipSlot = reader.ReadByte();
            var itemId = reader.ReadInt32();
            items.Add(new EquipChangeEntry(equipSlot, itemId));
        }

        var tail = new List<int>();
        while (reader.Remaining > 0)
        {
            tail.Add(reader.ReadByte());
        }

        return new ChangeEquipRequest(total, action, playerIndex, items, tail);
    }
}

public sealed class ChangeEquipHandler(GameContext game, ILogger<ChangeEquipHandler>? logger = null)
    : IPacketHandler<ChangeEquipRequest>
{
    // 装备大类名（仅日志可读性）。
    private static readonly IReadOnlyDictionary<int, string> EquipGroupNames = new Dictionary<int, string>
    {
        [4] = "情侣/戒指",
        [5] = "19类",
        [6] = "进阶卡",
        [7] = "卡牌类",
        [8] = "表情/动作",
        [9] = "装扮/背景",
        [10] = "特效/气泡",
    };

    private readonly ILogger _logger = logger ?? NullLogger<ChangeEquipHandler>.Instance;

    // 把复合槽位翻译成日志可读文本，例：0xD9(217) → 大类9(装扮/背景) 子槽 1。
    private static string DescribeSlot(int slot)
    {
        var group = slot / InventoryRules.EquipSlotsPerGroup;
        var sub = slot % InventoryRules.EquipSlotsPerGroup;
        var name = EquipGroupNames.TryGetValue(group, out var n) ? $"({n})" : "";
        return $"0x{slot:X}({slot}) → 大类{group}{name} 子槽{sub}";
    }

    public void Handle(ClientSession session, ChangeEquipRequest request)
    {
        if (request.PayloadLength < 2)
        {
            _logger.LogWarning("[ChangeEquipReq] 包体过短 ({PayloadLength}B), 忽略", request.PayloadLength);
            return;
        }

        _logger.LogDebug(
            "[ChangeEquipReq] action={Action} player={PlayerIndex} 解析={Count} tail={Tail} (payload {PayloadLength}B) {Items}",
            request.Action, request.PlayerIndex, request.Items.Count, request.Tail, request.PayloadLength,
            string.Join(", ", request.Items.Select(i => $"slot=0x{i.EquipSlot:X} item={i.ItemId}")));

        var player = HandlerSupport.Player(game, session);
        if (player is null)
        {
            return;
        }

        foreach (var item in request.Items)
        {
            if (item.ItemId == 0)
            {
                _logger.LogDebug(
                    "[ChangeEquipReq]   slot=0x{Slot:X} item=0 → 忽略 (客户端跳过空记录)", item.EquipSlot);
                continue;
            }

            // 水泡皮肤只有在真实装备槽（大类 10 子槽 9 → 0xF9）里才会被 op 100 下发；
            // 同批已有另一件水泡占装备槽时（换装）不警告，避免误报。
            if (item.EquipSlot == EquipSlot.Bag &&
                ItemDefCatalog.Find(item.ItemId)?.Category == ItemCategory.Bomb &&
                !request.Items.Any(other => other.EquipSlot != EquipSlot.Bag &&
                    ItemDefCatalog.Find(other.ItemId)?.Category == ItemCategory.Bomb))
            {
                _logger.LogDebug(
                    "[ChangeEquipReq]   ⚠️ 水泡皮肤 item={ItemId} 只进背包 (0xFF), 未占装备槽 → " +
                    "op 100 的 f32 保持 0, 对局内仍是默认水泡", item.ItemId);
            }
        }

        var result = game.Players.ApplyEquipChange(player.UserId, request.Items);

        foreach (var (unequippedSlot, unequippedItem) in result.UnequippedSlots)
        {
            _logger.LogInformation(
                "[ChangeEquipReq]   slot={Slot} → 卸下 item={ItemId} (上报为 0xFF 退回背包)",
                DescribeSlot(unequippedSlot), unequippedItem);
        }

        foreach (var item in request.Items)
        {
            if (item.ItemId == 0)
            {
                continue;
            }

            if (item.EquipSlot == EquipSlot.Bag)
            {
                _logger.LogDebug(
                    "[ChangeEquipReq]   slot=0xFF item={ItemId} → 背包 ({State})",
                    item.ItemId, result.AddedToBag.Contains(item.ItemId) ? "新入包" : "已存在, 跳过");
            }
            else
            {
                var wantGroup = item.EquipSlot / InventoryRules.EquipSlotsPerGroup;
                var gotGroup = InventoryRules.GroupOfItem(item.ItemId);
                var mismatch = gotGroup == -1
                    ? "  ⚠️ op 60 无该物品定义 → 客户端查不到会整条丢弃"
                    : gotGroup is >= 1 and <= 15 && gotGroup != wantGroup
                        ? $"  ⚠️ 大类不符(item category→{gotGroup}, 槽位→{wantGroup})"
                        : "";
                _logger.LogInformation(
                    "[ChangeEquipReq]   slot={Slot} → 装备 item={ItemId} ({Name}){Moved}{Mismatch}",
                    DescribeSlot(item.EquipSlot), item.ItemId,
                    ItemDefCatalog.Find(item.ItemId)?.Name ?? "无定义",
                    result.RemovedFromBag.Contains(item.ItemId) ? " [从背包移到装备]" : "",
                    mismatch);
            }
        }

        if (result.BagChanged)
        {
            _logger.LogDebug(
                "[ChangeEquipReq] 服务端背包: {Bag}", player.Items.Select(i => i.ItemId));
        }

        if (result.EquipChanged)
        {
            _logger.LogDebug(
                "[ChangeEquipReq] 服务端装备槽: {Equips}",
                player.Equips.Count == 0
                    ? "(空)"
                    : string.Join(", ", player.Equips.Select(e => $"0x{e.Key:X}={e.Value}")));

            // 房间阶段槽位外观刷新：客户端在房间内关闭背包/换装时本地槽位视图不会自动重绘，
            // 必须下发 S→C op 100 SetPlayer 触发重绘并清理脱下的装扮。
            var room = HandlerSupport.RoomOf(session);
            var roomSlotIdx = -1;
            if (room is not null)
            {
                for (var i = 0; i < room.Slots.Length; i++)
                {
                    if (ReferenceEquals(room.Slots[i].HumanClient, session) ||
                        room.Slots[i].HumanUserId == player.UserId)
                    {
                        roomSlotIdx = i;
                        break;
                    }
                }
            }

            if (room is not null && roomSlotIdx != -1)
            {
                room.BC(SetPlayerPacket.FromDomain(
                    slotId: roomSlotIdx,
                    slot: HandlerSupport.Meta(room.Slots[roomSlotIdx]),
                    player: player));
                _logger.LogDebug(
                    "[ChangeEquipReq] 房间槽位 {SlotIdx} 外观已通过 SetPlayer (op 100) 广播刷新", roomSlotIdx);
            }
        }
    }
}
