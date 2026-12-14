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
    // 在线状态行取值（原 PRESENCE_*）：0 未登录 / 10 在频道内 / 房间号哨兵 0xFFFF 不在任何房间。
    public const int PresenceNotLoggedIn = 0;
    public const int PresenceInChannel = 10;
    public const int PresenceNoRoom = 0xFFFF;

    // 频道名固定取第一个频道（原 EN_CHANNELS.first().name）。
    private const string FirstChannelName = "PopTag-Forever";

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
            Gender: 0,
            Motto: player?.Motto ?? "",
            GuildName: "",
            GuildRank: 0,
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
            Favorite: player?.Favorite ?? PlayerProfile.DefaultFavorite,
            SweetieName: "",
            Equips: equips,
            // 单机版自己固定显示「在当前频道」（状态 10），房间号默认哨兵值停在频道等待室。
            PresenceState: PresenceInChannel,
            ChannelName: FirstChannelName));
    }

    // 下发其他玩家的详细资料（他人名片）：优先从房间槽位或档案仓储查找；
    // 查不到时 presence 走默认值（未登录），与真实服务器「对方不在线」表现一致。
    public static void SendOtherUserInfo(GameContext game, ClientSession session, string targetCharName)
    {
        var room = HandlerSupport.RoomOf(session);
        var targetSlot = room?.Slots.FirstOrDefault(s =>
            string.Equals(
                HandlerSupport.ProtocolProfile(game, s)?.CharName,
                targetCharName,
                StringComparison.OrdinalIgnoreCase));
        var targetPlayer = (targetSlot is null ? null : HandlerSupport.ProtocolProfile(game, targetSlot)) ??
                           game.Players.FindByCharName(targetCharName);

        var equips = BuildEquipEntries(targetPlayer?.Inventory ?? StarterKit.DefaultInventory());
        var win = targetPlayer?.Win ?? 10;
        var draw = targetPlayer?.Draw ?? 0;
        var lose = targetPlayer?.Lose ?? 5;
        var exp = targetPlayer?.Exp ?? 500;
        var expPercent = targetPlayer is null
            ? Math.Clamp(exp, 0, AppearanceRules.ExpPercentMax)
            : AppearanceRules.ExpPercent(targetPlayer);

        session.Send(new UserInfoResultPacket(
            IsSelf: false,
            SlotIndex: 0,
            CharacterName: targetCharName,
            Gender: 0,
            Motto: targetPlayer?.Motto is { Length: > 0 } motto ? motto : PlayerProfile.DefaultMotto,
            GuildName: "",
            GuildRank: 0,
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
            Level: targetPlayer?.Level ?? PlayerProfile.DefaultLevel,
            Favorite: targetPlayer?.Favorite ?? PlayerProfile.DefaultFavorite,
            SweetieName: "",
            Equips: equips));
    }
}
