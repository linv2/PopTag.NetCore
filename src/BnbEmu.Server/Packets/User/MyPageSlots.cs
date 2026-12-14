using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// My Page 槽位：ItemId 物品定义 SN（0 空槽），Name 模型名（ItemDef.name，显示令牌不校验）。
public sealed record MyPageSlot(int ItemId = 0, string Name = "")
{
    public static readonly MyPageSlot Empty = new();

    public bool IsEmpty => ItemId == 0;

    // 只给 SN，模型名自动去 op 60 定义表解析（查不到留空）。
    public static MyPageSlot Of(int itemId) =>
        new(itemId, itemId == 0 ? "" : ItemDefCatalog.Find(itemId)?.Name ?? "");
}

// S→C op 200：My Page 快捷表情/动作槽位表（CUserInventoryMan 读取器）。
// E1(页数<=2) + 每页恒 8 槽 ×(E4(ItemId)+EncodeCipherStr(Name))；
// 少于 8 槽补空、多余忽略、超 2 页丢弃（客户端 16 槽数组多写越界）。
// 槽 7 为情侣槽。默认 2 页全空。
public sealed record MyPageSlotsPacket(
    IReadOnlyList<IReadOnlyList<MyPageSlot>>? Players = null) : OutboundPacket
{
    public const int SlotsPerPage = 8;
    public const int MaxPages = 2;
    public const int CoupleSlot = 7;

    public IReadOnlyList<IReadOnlyList<MyPageSlot>> Players { get; init; } =
        Players?.Select(page => (IReadOnlyList<MyPageSlot>)page.ToArray()).ToArray()
        ?? new IReadOnlyList<MyPageSlot>[]
        {
            Enumerable.Repeat(MyPageSlot.Empty, SlotsPerPage).ToArray(),
            Enumerable.Repeat(MyPageSlot.Empty, SlotsPerPage).ToArray(),
        };

    public override void Write(ref PacketWriter writer)
    {
        var pages = Players.Take(MaxPages).ToArray();
        writer.WriteByte(pages.Length);
        foreach (var page in pages)
        {
            for (var slot = 0; slot < SlotsPerPage; slot++)
            {
                var entry = slot < page.Count ? page[slot] : MyPageSlot.Empty;
                writer.WriteInt32(entry.ItemId);
                writer.WriteCipherString(entry.Name);
            }
        }
    }
}
