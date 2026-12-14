using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 81：进频道自动空包 —— 不是「进房」请求。用户进频道后无任何操作也会发出，
// 属进频道握手流程的一环；客户端发 81 后等整条「进频道握手推送」才继续发 274/281/276，
// 缺它客户端卡「正在连接」对话框。真实服务器不回 81 的逐包回应，而是跟发整条推送链，
// 线序见下方发送顺序（op 60 必须最先，op 198 里的物品要靠它查定义表）。
public sealed record JoinSessionRequest : IInboundPacket<JoinSessionRequest>
{
    public static JoinSessionRequest Parse(ref PacketReader reader) => new();
}

public sealed class JoinSessionHandler(GameContext game, ILogger<JoinSessionHandler>? logger = null)
    : IPacketHandler<JoinSessionRequest>
{
    private const string ChannelOpenSourceNotice = "本服务端为免费开源版本，如果你花钱买了它，你被骗了。";

    private readonly ILogger _logger = logger ?? NullLogger<JoinSessionHandler>.Instance;

    public void Handle(ClientSession session, JoinSessionRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        var lucci = player?.Lucci ?? PlayerProfile.DefaultLucci;
        var bomber = player?.Bomber ?? 0;

        // op 60 先按当前角色生成：所有 cat=3 表情/动作模型名都在里面。
        session.Send(ItemDefPacket.FromDomain(bomber, session.IsChinaClient));

        // op 198 是「全量真相」：客户端会先清空背包/装备再逐条重建，没写进清单的物品一律被清掉，
        // 故服务端认账的背包与装备必须并入清单（背包伪槽位 0xFF，装备用真实槽位）。
        var rawInventory = player?.Inventory ?? StarterKit.DefaultInventory();
        var inventory = UserInventoryPacket.EntriesOf(rawInventory);
        var bag = player?.Items ?? [];
        var equips = player?.Equips ?? new Dictionary<int, int>();
        _logger.LogInformation(
            "[JoinSessionReq] op 198 清单: 库存 {RawCount} 条 (背包 {BagCount} 件 + 装备 {EquipCount} 件) → 下发 {Count} 条",
            rawInventory.Count, bag.Count, equips.Count, inventory.Count);
        if (bag.Count > 0)
        {
            _logger.LogDebug("[JoinSessionReq] op 198 携带背包物品: {ItemIds}", bag.Select(i => i.ItemId));
        }

        if (equips.Count > 0)
        {
            _logger.LogDebug(
                "[JoinSessionReq] op 198 携带装备: {Equips}",
                string.Join(", ", equips.Select(e =>
                    $"0x{e.Key:X}(大类{e.Key / InventoryRules.EquipSlotsPerGroup}/子槽{e.Key % InventoryRules.EquipSlotsPerGroup})={e.Value}")));
        }

        // 先补一发 413 把背包容量抬到 8×50=400，否则 op 198 重建时物品会被当成「背包满」丢掉；
        // 批次末尾再发一次，因为 198 会把背包等级重置（413 必须排在 198 之后才生效）。
        session.Send(new UserInventoryInfoPacket());

        var rosterPlayer = player ?? game.Players.ActiveProfile;
        session.Send(
            new UserInventoryPacket(Inventories: [inventory, inventory]),
            new MyPageSlotsPacket(),
            // op 274×2：把两页 My Page 的情侣槽钉成当前角色卡，缺它客户端卡「正在连接」。
            new UserItemUpdatePacket(
                SlotType: 0, ItemId: ItemDefCatalog.CharacterCardItemId(bomber)),
            new UserItemUpdatePacket(
                SlotType: 1, ItemId: ItemDefCatalog.CharacterCardItemId(bomber)),
            new UserDynamicInfoValuePacket(Key: 0, Value: lucci),
            new FxConfigPacket(),
            new DynamicMapInfoPacket(),
            game.LobbyRooms.RoomList(),
            new ShopStringTablePacket(),
            // op 66 套装映射：真实服务器握手线序为 204→66→14（原版模拟器漏发，
            // replay enter 断言含 66）；与 op 258 回应同内容，主动下发对齐真服。
            new ShopPackageMapPacket(Entries: ShopPackageData.MapEntries),
            new ChannelsGameStatePacket(TailOnes: 2),
            // op 20 是本机玩家动态档案快照：第 12 栏 = 角色 ID，第 8 栏 = Lucci（发 0 会清零余额）。
            new UserDynamicInfoPacket(
                Bomber: bomber,
                Level: player?.Level ?? PlayerProfile.DefaultLevel,
                Lucci: lucci,
                Win: player?.Win ?? 0,
                Lose: player?.Lose ?? 0,
                Draw: player?.Draw ?? 0),
            new ShopVersionPacket(),
            new CoupleStateSyncPacket(),
            new WelcomeNoticePacket(),
            new UserInventoryInfoPacket(),
            JoinSessionResultPacket.FromDomain(
                game.LobbyClients()
                    .Select(c => HandlerSupport.Player(game, c))
                    .OfType<PlayerProfile>(),
                rosterPlayer.CharName, rosterPlayer.UserId),
            SessionListPacket.FromDomain(
                game.ConnectedClients()
                    .Select(c => HandlerSupport.Player(game, c))
                    .OfType<PlayerProfile>()),
            new ChatSystemNoticePacket(Text: ChannelOpenSourceNotice));

        // 每件已拥有物品先发 op 274 建背包向量，再发真实 op 198；
        // 缺 op 274 时 op 198 找不到水泡等非可穿戴类，整条丢弃。
        foreach (var item in rawInventory.Where(i => i.ItemId != 0))
        {
            session.Send(new UserItemUpdatePacket(
                SlotType: 0, ItemId: item.ItemId, Quantity: Math.Max(item.Count, 1)));
        }

        session.Send(new UserInventoryPacket(Inventories: [inventory, inventory]));
        if (game.Config.DebugMode)
        {
            session.Send(new ChatMessagePacket(SenderName: "//", Text: "发送 !help 查看调试命令"));
        }
    }

}
