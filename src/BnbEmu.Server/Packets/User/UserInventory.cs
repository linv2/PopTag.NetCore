using BnbEmu.Server.Codec;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// 背包/装备条目（op 198 单项）：Slot 为子槽或背包伪槽 0xFF，Token 为物品模型名令牌，
// ExpireDate 8B OLE 日期模板（默认两 E4(0) 的线上字节），Duration/Status 原样下发。
public sealed record UserInventoryEntry(
    int ItemId,
    int Slot = EquipSlot.Bag,
    int Param = 1,
    string Token = "",
    byte[]? ExpireDate = null,
    int Duration = 2400000,
    int Status = 255)
{
    // 默认到期模板：Encode4(0)+Encode4(0) 的线上字节（抓包常量会被解成假 OLE 日期）。
    public static readonly byte[] DefaultExpireDate =
        { 0x96, 0xCA, 0x53, 0x95, 0x96, 0xCA, 0x53, 0x95 };

    public byte[] ExpireDate { get; init; } =
        PacketEncoding.RequireLength(ExpireDate ?? DefaultExpireDate, 8, nameof(ExpireDate));

    public override string ToString() =>
        $"UserInventoryEntry {{ ItemId = {ItemId}, Slot = {Slot}, Param = {Param}, Token = {Token} }}";

    internal void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(ItemId);
        writer.WriteByte(Slot);
        writer.WriteInt32(Param);
        var token = Token.Length == 0 ? Array.Empty<byte>() : SsdCodec.EncodeName(Token);
        writer.WriteUInt16(token.Length);
        writer.WriteRawBytes(token);
        writer.WriteRawBytes(ExpireDate);
        writer.WriteInt32(Duration);
        writer.WriteByte(Status);
    }
}

// S→C op 198：穿戴装备与背包全量（ReadEquippedInventory 先清空再重建，是背包唯一真相源）。
// E1(库存份数) + 每份 E4(条数)+条目。依赖顺序：先 op 60 定义、背包向量建好，
// 已装备条目才过 FindOwnedItemById 闸门，故清单背包在前、已装备在后。
public sealed record UserInventoryPacket(
    IReadOnlyList<IReadOnlyList<UserInventoryEntry>> Inventories) : OutboundPacket
{
    public IReadOnlyList<IReadOnlyList<UserInventoryEntry>> Inventories { get; init; } =
        Inventories.Select(items => (IReadOnlyList<UserInventoryEntry>)items.ToArray()).ToArray();

    private static UserInventoryEntry ToPacketEntry(UserItemEntry item)
    {
        var def = ItemDefCatalog.Find(item.ItemId);
        var slot = item.IsEquipped
            // 水泡例外发复合槽原值，其余装备发子槽
            ? def?.Category == ItemCategory.Bomb
                ? item.EquipSlot!.Value
                : item.EquipSlot!.Value % InventoryRules.EquipSlotsPerGroup
            : EquipSlot.Bag;
        return new UserInventoryEntry(
            ItemId: item.ItemId,
            Slot: slot,
            Param: Math.Max(item.Count, 1),
            Token: def?.Name ?? "",
            Status: 255);
    }

    // 背包未穿戴条目（可排除指定 id）。
    public static IReadOnlyList<UserInventoryEntry> BagEntries(
        IEnumerable<UserItemEntry> items, IReadOnlySet<int>? excludeIds = null) =>
        items.Where(item => item.ItemId != 0 && !item.IsEquipped
                && (excludeIds is null || !excludeIds.Contains(item.ItemId)))
            .Select(ToPacketEntry)
            .ToArray();

    // 统一库存 → op 198 清单：背包先、已装备后。
    public static IReadOnlyList<UserInventoryEntry> EntriesOf(IEnumerable<UserItemEntry> inventory)
    {
        var valid = inventory.Where(item => item.ItemId != 0).ToArray();
        var bag = valid.Where(item => !item.IsEquipped).Select(ToPacketEntry);
        var equipped = valid.Where(item => item.IsEquipped).Select(ToPacketEntry);
        return bag.Concat(equipped).ToArray();
    }

    // 从玩家档案快照（单份库存）。
    public static UserInventoryPacket FromDomain(PlayerProfile profile) =>
        new(new IReadOnlyList<UserInventoryEntry>[] { EntriesOf(profile.Inventory) });

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Inventories.Count);
        foreach (var items in Inventories)
        {
            writer.WriteInt32(items.Count);
            foreach (var item in items)
            {
                item.Write(ref writer);
            }
        }
    }
}
