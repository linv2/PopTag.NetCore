using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.User;

// C→S op 73：客户端槽位角色/状态同步请求，包体 = E1(count) + count×E1(bomberId)。
// 触发点包括商城退出、个人名片首次打开、切换舞台、商城购买/装扮更新。
// ⚠️ 客户端在此包仅上报本地各槽位选中的角色 ID，不期望服务端回显 S→C op 73：
// 收到 op 73 UserInfoResult（isSelf=1、errCode=0）会无条件弹出个人名片对话框，
// 商城退出时回显会误弹账号资料界面。名片弹窗由 op 66 UserRestrictReq 精准触发。
// 商城/大厅里换角色只靠这个包上报（商城选角界面不发 op 273），所以必须写档案 Bomber；
// 上限 31 与「值没变就不写」依赖客户端掩码补丁（未打补丁只报 0..7，这里不猜、不兜底），
// 进阶角色仍由 ResolveEffectiveBomber 折回进阶形态。
public sealed record UserInfoRequest(IReadOnlyList<int> BomberIds) : IInboundPacket<UserInfoRequest>
{
    public static UserInfoRequest Parse(ref PacketReader reader)
    {
        var count = reader.ReadByte();
        var bomberIds = new int[count];
        for (var i = 0; i < count; i++)
        {
            bomberIds[i] = reader.ReadByte();
        }

        return new UserInfoRequest(bomberIds);
    }
}

public sealed class UserInfoHandler(GameContext game, ILogger<UserInfoHandler>? logger = null)
    : IPacketHandler<UserInfoRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<UserInfoHandler>.Instance;

    public void Handle(ClientSession session, UserInfoRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        var room = HandlerSupport.RoomOf(session);
        var userSlot = room?.Slots.FirstOrDefault(s =>
            ReferenceEquals(s.HumanClient, session) ||
            (player is not null && s.HumanUserId == player.UserId));

        if (request.BomberIds.Count > 0 && request.BomberIds[0] is >= 0 and <= 31)
        {
            var effective = CharacterRules.ResolveEffectiveBomber(request.BomberIds[0], player);
            if (player is not null && player.Bomber != effective)
            {
                _logger.LogInformation(
                    "[UserInfoReq] 角色同步: bomber {Old} → {Effective} (上报 {Reported})",
                    player.Bomber, effective, request.BomberIds[0]);
                game.Players.SelectBomber(player.UserId, effective);
            }

            if (userSlot is not null)
            {
                userSlot.Bomber = effective;
            }
        }
    }
}

// S→C op 73 名片下发（自己/他人），供 UserRestrictReq 调用。
// 自己名片带 500ms 连接级防抖：首次打开 MyPage 时 op 73 与 op 66 连续到达，
// 防抖避免重复回包；第二次打开只发 op 301 与 op 66，由 op 66 唤醒弹窗。
internal static class UserInfoSender
{
    // 在线状态行取值（原 PRESENCE_*）：0 未登录 / 10 在频道内 / 11 商城 /
    // 房间号哨兵 0xFFFF 不在任何房间（频道等待室）。
    public const int PresenceNotLoggedIn = Presence.NotLoggedIn;
    public const int PresenceInChannel = Presence.InChannel;
    public const int PresenceInShop = Presence.InShop;
    public const int PresenceNoRoom = Presence.NoRoom;

    // 单频道改造后唯一频道名，与频道表保持一致。
    private const string FirstChannelName = "PopTag-Forever";

    // 玩家信息面板的在线状态快照：状态码 + 频道名 + 房间号/房间名 + 广场标记。
    internal sealed record PresenceSnapshot(
        int State, string ChannelName, int RoomIndex, string RoomName, bool InSquare);

    // 按目标真实会话解析在线状态：无会话=离线；商城舞台=11；广场=10+广场标记；
    // 在房间（等待或对局中）=10+真实房号/房名；其余在线=10+等待室哨兵。
    // knownRoom 供房间槽位 Bot 等无会话但确实在房内的目标使用。
    // TODO 待逆向确认：协议未见「房间等待/对局中」独立字段，两者统一 In room 显示。
    internal static PresenceSnapshot ResolvePresence(
        GameContext game, ClientSession? targetSession, Game.Room? knownRoom = null)
    {
        if (targetSession is null && knownRoom is null)
        {
            return new PresenceSnapshot(PresenceNotLoggedIn, "", PresenceNoRoom, "", false);
        }

        var room = knownRoom ??
                   (targetSession is null
                       ? null
                       : HandlerSupport.RoomOf(targetSession) ?? game.RoomOf(targetSession) as Game.Room);
        var stage = targetSession?.Stage ?? HandlerSupport.RoomStage;
        var state = stage == HandlerSupport.ShopStage ? PresenceInShop : PresenceInChannel;
        return new PresenceSnapshot(
            State: state,
            ChannelName: FirstChannelName,
            RoomIndex: room?.SessionId ?? PresenceNoRoom,
            RoomName: room?.Name ?? "",
            InSquare: stage == 20);
    }

    private const long DebounceMs = 500;

    // 连接级上次下发时间（原 Netty AttributeKey），弱引用表随连接回收。
    private static readonly ConditionalWeakTable<ClientSession, StrongBox<long>> LastSendTime = new();

    // 名片里的装备槽位列表：直接读统一库存已穿戴条目，slot 只放子槽位（复合槽位 % 24），
    // 客户端按 itemId 查 op 60 定义表 category 自行还原装备大类。
    private static IReadOnlyList<UserEquipEntry> BuildEquipEntries(IReadOnlyList<UserItemEntry> inventory) =>
        inventory
            .Where(e => e.IsEquipped && e.ItemId != 0)
            .Select(e => new UserEquipEntry(
                ItemId: e.ItemId,
                Slot: e.EquipSlot!.Value % InventoryRules.EquipSlotsPerGroup,
                Param1: 1,
                Param2: 0))
            .ToArray();

    // 名片头像物品：已穿戴纸娃娃（cat 19 → 装备大类 5）子槽 0 的物品 id。
    // 自己名片客户端从本地库存 equip[5][0] 取图（sub_5DED92），
    // 他人名片只能靠名片包 +0x11C 字段（sub_5DE6E0），此前恒填 0 故头像空白。
    // 未穿戴纸娃娃时回 0，与自己名片无头像表现一致，不编造默认图。
    private static int AvatarItemIdOf(IReadOnlyList<UserItemEntry> inventory) =>
        inventory.FirstOrDefault(e =>
            e.IsEquipped && e.ItemId != 0 &&
            e.EquipSlot!.Value % InventoryRules.EquipSlotsPerGroup == 0 &&
            InventoryRules.GroupOfItem(e.ItemId) == 5)?.ItemId ?? 0;

    public static void SendUserInfo(
        GameContext game, ClientSession session, int slotIndex = 0, ILogger? logger = null)
    {
        var now = Environment.TickCount64;
        var box = LastSendTime.GetOrCreateValue(session);
        if (now - box.Value < DebounceMs)
        {
            return;
        }

        box.Value = now;

        var player = HandlerSupport.Player(game, session);
        var charName = player?.CharName is { Length: > 0 } name
            ? name
            : game.Players.ActiveProfile.CharName;
        var lucci = player?.Lucci ?? PlayerProfile.DefaultLucci;

        // 先同步客户端 Lucci 动态属性（玩家槽 0）。
        session.Send(new UserDynamicInfoValuePacket(Key: 0, Value: lucci));

        // 安全约束：个人名片对话框仅分配 2 个槽位（0=自己，1=对比目标），
        // 超过 1 会堆越界崩溃，必须夹到 0..1。
        var safeSlotIndex = Math.Clamp(slotIndex, 0, 1);

        var presence = ResolvePresence(game, session);
        var inventory = player?.Inventory ?? StarterKit.DefaultInventory();
        var equips = BuildEquipEntries(inventory);
        if (equips.Count > 0)
        {
            logger?.LogDebug(
                "[UserInfoReq] op 73 装备槽: {Equips}",
                string.Join(", ", equips.Select(e => $"{e.ItemId}@{e.Slot}")));
        }

        logger?.LogDebug(
            "[UserInfoReq] op 73 进度: level={Level} exp={Exp}(千分比 {ExpPercent}) 战绩={Win}/{Draw}/{Lose}",
            player?.Level ?? PlayerProfile.DefaultLevel,
            player?.Exp ?? 0,
            player is null ? 0 : AppearanceRules.ExpPercent(player),
            player?.Win ?? 0, player?.Draw ?? 0, player?.Lose ?? 0);

        session.Send(new UserInfoResultPacket(
            IsSelf: true,
            SlotIndex: safeSlotIndex,
            CharacterName: charName,
            Gender: player?.Gender ?? 0,
            Motto: player?.Motto ?? "",
            Birthday: player?.Birthday ?? "",
            ProfilePublic: player?.ProfilePublic ?? true,
            CoupleNotice: player?.CoupleNotice ?? "",
            CoupleMessage: player?.CoupleMessage ?? "",
            Win: player?.Win ?? 0,
            Draw: player?.Draw ?? 0,
            Lose: player?.Lose ?? 0,
            CurExp: player?.Exp ?? 0,
            MaxExp: 1000,
            ExpPercent: player is null ? 0 : AppearanceRules.ExpPercent(player),
            RecentWin: player?.Win ?? 0,
            RecentLose: player?.Lose ?? 0,
            RecentDraw: player?.Draw ?? 0,
            RankedWin: player?.Win ?? 0,
            RankedDraw: player?.Draw ?? 0,
            RankedLose: player?.Lose ?? 0,
            Level: player?.Level ?? PlayerProfile.DefaultLevel,
            AvatarItemId: AvatarItemIdOf(inventory),
            Favorite: player?.Favorite ?? PlayerProfile.DefaultFavorite,
            // +0x2C 目标名：自己名片仅名字控件用，不触发 op 288 立绘回查。
            TargetNameForAvatar: charName,
            Equips: equips,
            // 自己也按真实会话状态显示：在房间带真实房号/房名，商城/广场各走对应标记，
            // 大厅为频道等待室，不再固定写等待室。
            PresenceState: presence.State,
            ChannelName: presence.ChannelName,
            RoomIndex: presence.RoomIndex,
            RoomName: presence.RoomName,
            InSquare: presence.InSquare));
    }

    // 下发其他玩家的详细资料（他人名片）：优先从查看者所在房间槽位或档案仓储查找，
    // 在线状态按目标真实会话解析（在线/商城/广场/房间号/房名），离线回未登录；
    // 查无此人不编造战绩/经验/装备，全部回零值 + 未登录，避免脏数据误导面板。
    public static void SendOtherUserInfo(GameContext game, ClientSession session, string targetCharName)
    {
        var room = HandlerSupport.RoomOf(session);
        var targetSlot = room?.Slots.FirstOrDefault(s =>
            string.Equals(
                HandlerSupport.ProtocolProfile(game, s)?.CharName,
                targetCharName,
                StringComparison.OrdinalIgnoreCase));
        var targetPlayer = (targetSlot is null ? null : HandlerSupport.ProtocolProfile(game, targetSlot)) ??
                           (string.IsNullOrWhiteSpace(targetCharName)
                               ? null
                               : game.Players.FindByCharName(targetCharName));

        // 目标在线会话（真人）；房间槽位 Bot 无会话，但确实在房内，按所在房间显示。
        var targetSession = targetPlayer is null
            ? null
            : game.ConnectedClients().FirstOrDefault(c => c.PlayerId == targetPlayer.UserId);
        var knownRoom = targetSession is null && targetSlot?.BotOccupant is not null ? room : null;
        var presence = ResolvePresence(game, targetSession, knownRoom);

        var equips = targetPlayer is null
            ? Array.Empty<UserEquipEntry>()
            : BuildEquipEntries(targetPlayer.Inventory);
        var win = targetPlayer?.Win ?? 0;
        var draw = targetPlayer?.Draw ?? 0;
        var lose = targetPlayer?.Lose ?? 0;
        var exp = targetPlayer?.Exp ?? 0;
        var expPercent = targetPlayer is null ? 0 : AppearanceRules.ExpPercent(targetPlayer);

        session.Send(new UserInfoResultPacket(
            IsSelf: false,
            SlotIndex: 0,
            CharacterName: targetPlayer?.CharName ?? targetCharName,
            Gender: targetPlayer?.Gender ?? 0,
            Motto: targetPlayer?.Motto ?? "",
            Birthday: targetPlayer?.Birthday ?? "",
            ProfilePublic: targetPlayer?.ProfilePublic ?? true,
            CoupleNotice: targetPlayer?.CoupleNotice ?? "",
            CoupleMessage: targetPlayer?.CoupleMessage ?? "",
            Win: win,
            Draw: draw,
            Lose: lose,
            CurExp: exp,
            MaxExp: 1000,
            ExpPercent: expPercent,
            RecentWin: win,
            RecentLose: lose,
            RecentDraw: draw,
            RankedWin: win,
            RankedDraw: draw,
            RankedLose: lose,
            Level: targetPlayer?.Level ?? 0,
            AvatarItemId: targetPlayer is null ? 0 : AvatarItemIdOf(targetPlayer.Inventory),
            Favorite: targetPlayer?.Favorite ?? "",
            // +0x2C 目标名：客户端据此发 op 288 回查 op 223 本人装扮立绘，
            // 亦为立绘名字标签；此前恒空串故对方装扮形象空白。查无此人填请求名，
            // op 288 查不到不回包，立绘保持空白。
            TargetNameForAvatar: targetPlayer?.CharName ?? targetCharName,
            Equips: equips,
            PresenceState: presence.State,
            ChannelName: presence.ChannelName,
            RoomIndex: presence.RoomIndex,
            RoomName: presence.RoomName,
            InSquare: presence.InSquare));
    }
}
