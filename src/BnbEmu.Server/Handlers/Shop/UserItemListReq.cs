using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 264：背包资料查询（空包）。回包用 S→C op 198 UserInventory 全量重建背包+装备，
// 不能用 op 320（商城专用按商品定义塞一件，在大厅/频道里会被静默丢弃）。
// 与进频道一致直接读玩家统一库存，保证「全量真相」一致。
public sealed record UserItemListRequest : IInboundPacket<UserItemListRequest>
{
    public static UserItemListRequest Parse(ref PacketReader reader) => new();
}

public sealed class UserItemListHandler(GameContext game, ILogger<UserItemListHandler>? logger = null)
    : IPacketHandler<UserItemListRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<UserItemListHandler>.Instance;

    public void Handle(ClientSession session, UserItemListRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        var rawInventory = player?.Inventory ?? StarterKit.DefaultInventory();
        var inventory = UserInventoryPacket.EntriesOf(rawInventory);
        if (player is not null)
        {
            _logger.LogInformation(
                "[UserItemListReq] op 198 清单: 背包 {BagCount} 件 + 装备 {EquipCount} 件 → 共 {Count} 条",
                player.Items.Count, player.Equips.Count, inventory.Count);
        }

        session.Send(new UserInventoryPacket(Inventories: [inventory, inventory]));
    }
}
