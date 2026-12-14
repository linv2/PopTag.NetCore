using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 60：物品唯一定义表（进频道批次回应）。
// 按玩家当前角色重建（更新 cat=3 表情/动作定义的模型名与 skinId；传错不改当前选中角色）。
// 实体快照 Data.ItemDefCatalog 生成的块字节；也可直接传条目表在构造时编码。
public sealed record ItemDefPacket(byte[] Blob) : OutboundPacket
{
    public byte[] Blob { get; init; } = Blob.ToArray();

    // 按角色取缓存块（china 为汉化客户端变体）。
    public static ItemDefPacket FromDomain(int bomber = 0, bool china = false) =>
        new(ItemDefCatalog.BlobFor(bomber, china));

    // 传条目表编码；items 为 null 时等价角色 0（原版重载语义）。
    public static ItemDefPacket FromItems(IReadOnlyList<ItemDefEntry>? items, bool china = false) =>
        items is null ? FromDomain(0, china) : new ItemDefPacket(ItemDefCatalog.Encode(items, china));

    public override string ToString() => $"ItemDefPacket {{ Blob = <{Blob.Length}B> }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(Blob.Length);
        writer.WriteRawBytes(Blob);
    }
}
