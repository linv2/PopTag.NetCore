// 移植自 BnbEmu main/kotlin/bnbemu/server/Room.kt（基线 e5f5491），逐函数对照。
// 原版 companion 全局 registry/current 收敛为 GameContext.Rooms/CurrentRoom；
// 全部状态变更在 GameExecutor 单线程串行（AssertInEventLoop 守卫）。
using System.Net;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;

namespace BnbEmu.Server.Game;

/// <summary>房间模式（由 SessionMode/SessionType 派生，见 <see cref="Room.Mode"/>）。</summary>
public enum RoomMode
{
    /// <summary>练习房（sessionType=15 或未识别组合）。</summary>
    Practice,

    /// <summary>激战房（sessionType=16，槽 4..7 为 NPC）。</summary>
    AiBattle,

    /// <summary>怪物模式（sessionType=14）。</summary>
    Monster,

    /// <summary>普通 PvP 房（sessionType=0 且 sessionMode!=0，可加服务端 Bot）。</summary>
    NormalPvp,
}

/// <summary>
/// 房间状态机：8 槽布局、真人加入/离开与房主迁移、服务端 Bot 管理、开局接线
/// （BattleSession + MonsterBattleController + BotBattleRunner）、回房与解散。
/// 实现 <see cref="IBattleRoom"/> 供 UDP 桥接按房路由；注册表归 GameContext。
/// </summary>
public sealed class Room : IBattleRoom
{
    /// <summary>未分配大厅房号时的默认会话 ID（练习房固定 75）。</summary>
    public const int DefaultSessionId = 75;

    /// <summary>开局失败码：有人未准备。</summary>
    public const int StartErrNotAllReady = 2;

    /// <summary>开局失败码：人数不足。</summary>
    public const int StartErrNeedMorePlayers = 3;

    /// <summary>开局失败码：缺少对手队伍。</summary>
    public const int StartErrNeedOpponentTeam = 4;

    public Room(GameContext game, BattleConfig? battleConfig = null)
    {
        Game = game;
        BattleConfig = battleConfig ?? game.Config.Battle;
        var defaultMap = MapCatalog.RefByName("Patrit14") ?? MapCatalog.Refs.FirstOrDefault();
        MapId = defaultMap?.MapId ?? 0;
        ActiveMapId = MapId;
        ThemeId = defaultMap?.ThemeId ?? 0;
        for (var i = 0; i < Slots.Length; i++)
        {
            Slots[i] = new Slot();
        }
    }

    public GameContext Game { get; }

    /// <summary>8 个房间槽位（下标即槽号）。</summary>
    public Slot[] Slots { get; } = new Slot[DomainConstants.MaxSessionSlots];

    /// <summary>本房战斗配置快照（开局时传给 BattleSession，可由测试/GM 整体替换）。</summary>
    public BattleConfig BattleConfig { get; set; }

    /// <summary>当前对局；null 表示在房间准备阶段。</summary>
    public BattleSession? Battle { get; private set; }

    /// <summary>房主在对局中离开后置位：本局结束回房时整房解散回大厅。</summary>
    public bool DissolveAfterBattle { get; internal set; }

    /// <summary>大厅房号（op 87/83 的 SessionId）。</summary>
    public int SessionId { get; set; } = DefaultSessionId;

    /// <summary>房主 userId；0 表示未指定（按槽 0 判定）。</summary>
    public int OwnerUserId { get; set; }

    /// <summary>C→S op 75 的 sessionMode 原样保存。</summary>
    public int SessionMode { get; set; }

    /// <summary>房间类型（SessionKind：0 普通/14 怪物/15 练习/16 激战）。</summary>
    public int SessionType { get; set; } = SessionKind.Practice;

    /// <summary>规则 ID（抓包基准 66）。</summary>
    public int RuleId { get; set; } = 66;

    /// <summary>房名。</summary>
    public string Name { get; set; } = "";

    /// <summary>房间密码（空表示无密码；不进日志）。</summary>
    public string Password { get; set; } = "";

    /// <summary>房主本地玩家（1P/2P）上报的角色列表。</summary>
    public IReadOnlyList<int> LocalBombers { get; set; } = Array.Empty<int>();

    /// <summary>房间所选地图 ID。</summary>
    public int MapId { get; set; }

    /// <summary>当前对局实际加载的地图 ID（怪物换盘时更新）。</summary>
    public int ActiveMapId { get; set; }

    /// <summary>地图主题 ID。</summary>
    public int ThemeId { get; set; }

    /// <summary>房间模式派生：14 怪物、16 激战、0 且 sessionMode!=0 普通 PvP、其余练习。</summary>
    public RoomMode Mode => SessionType switch
    {
        SessionKind.Monster => RoomMode.Monster,
        SessionKind.Battle => RoomMode.AiBattle,
        SessionKind.Normal when SessionMode != 0 => RoomMode.NormalPvp,
        _ => RoomMode.Practice,
    };

    public bool IsAiBattle => Mode == RoomMode.AiBattle;

    public bool IsMonsterMode => Mode == RoomMode.Monster;

    public bool IsNormalPvp => Mode == RoomMode.NormalPvp;

    // ---- IBattleRoom ----
    public int RoomId => SessionId;

    public IReadOnlyCollection<ClientSession> Clients => UniqueClients;

    public bool HasBattle => Battle is not null;

    public bool IsBattleDestroyed => Battle?.IsDestroyed ?? true;

    /// <summary>房内真人连接去重集合（同连接 1P/2P 只算一条）。</summary>
    public IReadOnlyCollection<ClientSession> UniqueClients =>
        Slots.Where(s => s.HumanClient is not null).Select(s => s.HumanClient!).Distinct().ToArray();

    public int? HumanUserIdAtSlot(int slotId) =>
        slotId >= 0 && slotId < Slots.Length ? Slots[slotId].HumanUserId : null;

    /// <summary>投递到游戏线程执行；已在游戏线程时同步执行（UDP 桥接入口）。</summary>
    public void Post(Action action)
    {
        if (Game.Executor.IsOnGameThread)
        {
            action();
        }
        else
        {
            Game.Executor.Post(action);
        }
    }

    public void OnHumanUdpProbe(IPEndPoint sender) => Battle?.OnHumanUdpProbe(sender);

    public void OnHumanUdpMove(int slotId, int posX, int posY, int action) =>
        Battle?.OnHumanUdpMove(slotId, posX, posY, action);

    public bool ClaimHumanCrossProbe(int fromSlot, int toSlot, IPEndPoint target) =>
        Battle?.ClaimHumanCrossProbe(fromSlot, toSlot, target) ?? false;

    /// <summary>断言当前在游戏逻辑线程（原版 check 语义，防并发改房间状态）。</summary>
    public void AssertInEventLoop()
    {
        if (!Game.Executor.IsOnGameThread)
        {
            throw new InvalidOperationException("房间状态只能在游戏逻辑线程修改");
        }
    }

    /// <summary>房主槽号：第一个带 Chief 位的真人槽，否则 0。</summary>
    public int ChiefSlotIndex()
    {
        for (var i = 0; i < Slots.Length; i++)
        {
            if (Slots[i].Occupant is SlotOccupant.Human && (Slots[i].State & SlotFlag.Chief) != 0)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// 解析客户端上报槽号到本房真人槽：支持同连接 1P/2P；上报 255/65535 且该连接只占一槽时映射该槽。
    /// </summary>
    public int? ResolveHumanSlot(ClientSession client, int reportedSlot)
    {
        if (reportedSlot >= 0 && reportedSlot < Slots.Length &&
            ReferenceEquals(Slots[reportedSlot].HumanClient, client))
        {
            return reportedSlot;
        }

        if (reportedSlot is 255 or 65535)
        {
            var mine = Enumerable.Range(0, Slots.Length)
                .Where(i => ReferenceEquals(Slots[i].HumanClient, client))
                .ToArray();
            if (mine.Length == 1)
            {
                return mine[0];
            }
        }

        return null;
    }

    /// <summary>槽位阵营：普通 PvP 按颜色，客户端 AI 归 AI 队，其余归真人队。</summary>
    public int TeamIdForSlot(int slotIdx)
    {
        if (slotIdx < 0 || slotIdx >= Slots.Length)
        {
            return GameResultPacket.WinnerTeamHuman;
        }

        var slot = Slots[slotIdx];
        if (IsNormalPvp)
        {
            return slot.Color & SlotFlag.ColorMask;
        }

        return slot.Occupant is SlotOccupant.ClientAi
            ? GameResultPacket.WinnerTeamAi
            : GameResultPacket.WinnerTeamHuman;
    }

    /// <summary>按当前模式初始化 8 槽布局（建房时调用，房主坐槽 0）。</summary>
    public void InitializeLayout(PlayerProfile player, ClientSession client, IReadOnlyList<int>? requestedBombers = null)
    {
        AssertInEventLoop();
        var requested = requestedBombers is { Count: > 0 } ? requestedBombers[0] : (int?)null;
        var effective = CharacterRules.ResolveRoomEntryBomber(requested, player);
        Game.Players.SelectBomber(player.UserId, effective);

        Slots[0].AssignHuman(player.UserId, client);
        Slots[0].State = SlotFlag.Chief;
        Slots[0].Bomber = effective;
        Slots[0].Color = 0;
        client.Room = this;

        switch (Mode)
        {
            case RoomMode.Practice:
                for (var i = 1; i < Slots.Length; i++)
                {
                    Slots[i].AssignClientAi();
                    Slots[i].State = 0;
                    Slots[i].Bomber = (int)CharacterType.Boz;
                    Slots[i].Color = 7;
                }

                break;
            case RoomMode.NormalPvp:
                for (var i = 1; i < Slots.Length; i++)
                {
                    Slots[i].Clear();
                    Slots[i].State = 0;
                    Slots[i].Bomber = 0;
                    Slots[i].Color = 0;
                }

                AutoFillServerBots(broadcast: false);
                break;
            case RoomMode.Monster:
                for (var i = 1; i < Slots.Length; i++)
                {
                    Slots[i].Clear();
                    Slots[i].State = SlotFlag.Closed;
                    Slots[i].Bomber = 0;
                    Slots[i].Color = 0;
                }

                break;
            case RoomMode.AiBattle:
                for (var i = 1; i < Slots.Length; i++)
                {
                    if (i <= 3)
                    {
                        Slots[i].Clear();
                        Slots[i].State = SlotFlag.Closed;
                        Slots[i].Bomber = 0;
                        Slots[i].Color = 0;
                    }
                    else
                    {
                        Slots[i].AssignClientAi();
                        Slots[i].State = 0;
                        Slots[i].Bomber = NpcDefaultBomberForSlot(i);
                        Slots[i].Color = 7;
                    }
                }

                break;
        }
    }

    /// <summary>
    /// 真人加入房间（支持本地多人 playerCount 占多槽）；成功返回所占槽号列表，失败返回 null。
    /// </summary>
    public IReadOnlyList<int>? JoinHuman(
        PlayerProfile player,
        ClientSession client,
        int playerCount = 1,
        IReadOnlyList<int>? requestedBombers = null)
    {
        AssertInEventLoop();
        if (Battle is not null)
        {
            return null;
        }

        var count = Math.Clamp(playerCount, 1, Slots.Length);
        if (Slots.Any(s => ReferenceEquals(s.HumanClient, client)))
        {
            return null;
        }

        IEnumerable<int> range = Mode switch
        {
            RoomMode.AiBattle or RoomMode.Monster => Enumerable.Range(1, 3),
            _ => Slots[0].Occupant is SlotOccupant.Empty && (Slots[0].State & SlotFlag.Chief) != 0
                ? Enumerable.Range(0, Slots.Length)
                : Enumerable.Range(1, Slots.Length - 1),
        };
        var candidates = range.Where(i => Slots[i].Occupant is not SlotOccupant.Human).Take(count).ToArray();
        if (candidates.Length < count)
        {
            return null;
        }

        var joined = new List<int>(count);
        for (var k = 0; k < candidates.Length; k++)
        {
            var idx = candidates[k];
            var slot = Slots[idx];
            var wasServerBot = slot.Occupant is SlotOccupant.ServerBot;
            var previousColor = slot.Color;
            var wasChief = (slot.State & SlotFlag.Chief) != 0;
            var requested = requestedBombers is not null && k < requestedBombers.Count
                ? requestedBombers[k]
                : (int?)null;
            var bomber = k == 0
                ? CharacterRules.ResolveRoomEntryBomber(requested, player)
                : requested is >= 0 and <= DomainConstants.MaxBomberId
                    ? CharacterRules.ResolveEffectiveBomber(requested.Value, player)
                    : CharacterRules.ResolveEffectiveBomber(player.Bomber, player);

            slot.AssignHuman(player.UserId, client);
            slot.State = wasChief ? SlotFlag.Chief : 0;
            slot.Bomber = bomber;
            slot.Color = wasChief
                ? 0
                : IsNormalPvp
                    ? wasServerBot || previousColor != 0 ? previousColor : DefaultOpponentColor(ChiefSlotIndex())
                    : 8;
            if (k == 0)
            {
                Game.Players.SelectBomber(player.UserId, bomber);
            }

            joined.Add(idx);
        }

        client.Room = this;
        this.SyncLobby();
        Game.Logger?.LogInformation(
            "[Room] 玩家加入 room={Room} user={User} slots={Slots}", SessionId, player.UserId, string.Join(",", joined));
        return joined;
    }

    /// <summary>该连接是否为房主。</summary>
    public bool IsOwner(ClientSession client)
    {
        if (OwnerUserId != 0)
        {
            return Slots.Any(s => s.HumanUserId == OwnerUserId && ReferenceEquals(s.HumanClient, client));
        }

        var first = Enumerable.Range(0, Slots.Length).FirstOrDefault(i => Slots[i].IsOccupied, -1);
        return first == 0 && ReferenceEquals(Slots[0].HumanClient, client);
    }

    /// <summary>
    /// 真人离开房间：释放其全部槽、通知对局断线、房主迁移；无人剩下时整房销毁。
    /// 返回释放的槽号列表。
    /// </summary>
    public IReadOnlyList<int> LeaveMember(ClientSession client)
    {
        AssertInEventLoop();
        var released = new List<int>();
        var packets = new List<OutboundPacket>();
        var wasChief = false;
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            if (!ReferenceEquals(slot.HumanClient, client))
            {
                continue;
            }

            wasChief |= (slot.State & SlotFlag.Chief) != 0;
            var userId = slot.HumanUserId ?? 0;
            slot.Clear();
            slot.State = wasChief && i == ChiefSlotIndex() ? SlotFlag.Chief : slot.State & SlotFlag.Chief;
            slot.Bomber = 0;
            slot.Color = 0;
            released.Add(i);
            packets.Add(new RemovePlayerPacket(i, userId));
            Battle?.OnHumanDisconnect(i);
        }

        if (ReferenceEquals(client.Room, this))
        {
            client.Room = null;
        }

        var remainingHumans = Enumerable.Range(0, Slots.Length)
            .Where(i => Slots[i].Occupant is SlotOccupant.Human)
            .ToArray();
        if (remainingHumans.Length == 0)
        {
            // 只剩 Bot/AI 的对局无人驱动，不能留空房
            Destroy();
            return released;
        }

        if (wasChief && remainingHumans.All(i => (Slots[i].State & SlotFlag.Chief) == 0))
        {
            var newChief = remainingHumans[0];
            Slots[newChief].State |= SlotFlag.Chief;
            Slots[newChief].State &= ~SlotFlag.Ready;
            var profile = Slots[newChief].HumanProfile(Game);
            packets.Add(SetPlayerPacket.FromDomain(newChief, Slots[newChief].ToSnapshot(), profile));
            Game.Logger?.LogInformation("[Room] 房主迁移 room={Room} newChiefSlot={Slot}", SessionId, newChief);
        }

        foreach (var remaining in UniqueClients)
        {
            remaining.Send(packets.ToArray());
        }

        this.SyncLobby();
        Game.Logger?.LogInformation(
            "[Room] 玩家离开 room={Room} slots={Slots}", SessionId, string.Join(",", released));
        return released;
    }

    /// <summary>加入服务端 Bot（仅普通 PvP 且未开局）；成功返回槽号。</summary>
    public int? AddServerBot(
        int? slotIdx = null,
        int? bomber = null,
        int? color = null,
        string brainId = BotBrainRegistry.DefaultBrainId,
        string? name = null,
        bool broadcast = true)
    {
        AssertInEventLoop();
        if (!IsNormalPvp || Battle is not null || !BotBrainRegistry.Exists(brainId))
        {
            return null;
        }

        int? target = slotIdx;
        if (target is { } specified)
        {
            if (specified < 0 || specified >= Slots.Length || Slots[specified].IsOccupied)
            {
                return null;
            }
        }
        else
        {
            target = Enumerable.Range(0, Slots.Length)
                .FirstOrDefault(i => !Slots[i].IsOccupied && (Slots[i].State & SlotFlag.Closed) == 0, -1);
            if (target < 0)
            {
                target = Enumerable.Range(0, Slots.Length).FirstOrDefault(i => !Slots[i].IsOccupied, -1);
            }

            if (target < 0)
            {
                return null;
            }
        }

        var idx = target.Value;
        var profile = BotCatalog.CreateProfile(idx, bomber, name);
        var slot = Slots[idx];
        slot.AssignServerBot(profile, brainId);
        slot.State = 0;
        slot.Bomber = profile.Bomber;
        slot.Color = color ?? DefaultOpponentColor(ChiefSlotIndex());

        var ready = true;
        try
        {
            var brain = BotBrainRegistry.Create(brainId);
            var intent = brain.DecideRoom(new BotRoomObservation(idx, false, slot.Color, slot.Bomber, MapId));
            if (intent.Color is { } intentColor)
            {
                slot.Color = intentColor & SlotFlag.ColorMask;
            }

            if (intent.Bomber is { } intentBomber)
            {
                slot.Bomber = intentBomber & SlotFlag.BomberMask;
                profile.Bomber = slot.Bomber;
            }

            ready = intent.Ready ?? true;
        }
        catch (Exception ex)
        {
            Game.Logger?.LogWarning(ex, "[Room] Bot 大脑 DecideRoom 异常 brain={Brain}", brainId);
        }

        if (ready)
        {
            slot.State |= SlotFlag.Ready;
        }

        if (broadcast && UniqueClients.Count > 0)
        {
            var packets = new List<OutboundPacket>
            {
                new PracticeSlotReadyPacket(idx, 2),
                SetPlayerPacket.FromDomain(idx, slot.ToSnapshot(), profile),
                new SelectColorPacket(idx, slot.Color, Extended: true),
                new SlotBomberPacket(idx, slot.Bomber),
            };
            if (ready)
            {
                packets.Add(new SetPlayerReadyResultPacket(idx, slot.ToSnapshot()));
            }

            BC(packets.ToArray());
        }

        this.SyncLobby();
        Game.Logger?.LogInformation(
            "[Room] 服务端 Bot 入座 room={Room} slot={Slot} brain={Brain}", SessionId, idx, brainId);
        return idx;
    }

    /// <summary>移除服务端 Bot；对局中拒绝。</summary>
    public bool RemoveServerBot(int slotIdx, bool banned = false, bool broadcast = true)
    {
        AssertInEventLoop();
        if (Battle is not null || slotIdx < 0 || slotIdx >= Slots.Length)
        {
            return false;
        }

        var slot = Slots[slotIdx];
        if (slot.Occupant is not SlotOccupant.ServerBot bot)
        {
            return false;
        }

        var userId = bot.Profile.UserId;
        slot.Clear();
        slot.State = 0;
        slot.Bomber = 0;
        slot.Color = 0;
        if (broadcast)
        {
            BC(new RemovePlayerPacket(slotIdx, userId, banned));
        }

        this.SyncLobby();
        return true;
    }

    /// <summary>按配置自动补齐服务端 Bot（建普通 PvP 房时调用）。</summary>
    public IReadOnlyList<int> AutoFillServerBots(int? count = null, string? brainId = null, int? bomber = null, bool broadcast = false)
    {
        AssertInEventLoop();
        if (!IsNormalPvp || Battle is not null)
        {
            return Array.Empty<int>();
        }

        var roomConfig = Game.Config.Room;
        var wanted = Math.Clamp(count ?? roomConfig.AutoBotCount, 0, Slots.Length - 1);
        var brain = (brainId ?? roomConfig.AutoBotBrain).Trim().ToLowerInvariant();
        if (!BotBrainRegistry.Exists(brain))
        {
            Game.Logger?.LogWarning("[Room] 未知 Bot 大脑 {Brain}，回落 dummy", brain);
            brain = BotBrainRegistry.DefaultBrainId;
        }

        var seated = new List<int>();
        for (var i = 0; i < wanted; i++)
        {
            // 注：原版注释称阵营交替形成 2v2，但实际代码恒传对手色；逐函数对照保留实际行为。
            var slot = AddServerBot(
                bomber: bomber ?? roomConfig.AutoBotBomber,
                color: DefaultOpponentColor(ChiefSlotIndex()),
                brainId: brain,
                broadcast: broadcast);
            if (slot is null)
            {
                break;
            }

            seated.Add(slot.Value);
        }

        return seated;
    }

    /// <summary>设置协议真人槽（真人/Bot）准备态；房主永不 Ready。</summary>
    public bool SetSlotReady(int slotIdx, bool ready, bool broadcast = true)
    {
        AssertInEventLoop();
        if (slotIdx < 0 || slotIdx >= Slots.Length || !Slots[slotIdx].IsProtocolHuman)
        {
            return false;
        }

        var slot = Slots[slotIdx];
        if ((slot.State & SlotFlag.Chief) != 0)
        {
            slot.State &= ~SlotFlag.Ready;
        }
        else if (ready)
        {
            slot.State |= SlotFlag.Ready;
        }
        else
        {
            slot.State &= ~SlotFlag.Ready;
        }

        if (broadcast)
        {
            BC(new SetPlayerReadyResultPacket(slotIdx, slot.ToSnapshot()));
        }

        this.SyncLobby();
        return true;
    }

    /// <summary>设置槽位颜色/队伍并广播。</summary>
    public bool SetSlotColor(int slotIdx, int color, bool broadcast = true)
    {
        AssertInEventLoop();
        if (slotIdx < 0 || slotIdx >= Slots.Length || !Slots[slotIdx].IsOccupied)
        {
            return false;
        }

        Slots[slotIdx].Color = color & SlotFlag.ColorMask;
        if (broadcast)
        {
            BC(new SelectColorPacket(slotIdx, Slots[slotIdx].Color, Extended: IsNormalPvp));
        }

        return true;
    }

    /// <summary>设置槽位角色并广播（Bot 档案同步）。</summary>
    public bool SetSlotBomber(int slotIdx, int bomber, bool broadcast = true)
    {
        AssertInEventLoop();
        if (slotIdx < 0 || slotIdx >= Slots.Length || !Slots[slotIdx].IsOccupied)
        {
            return false;
        }

        var slot = Slots[slotIdx];
        slot.Bomber = bomber & SlotFlag.BomberMask;
        if (slot.Occupant is SlotOccupant.ServerBot bot)
        {
            bot.Profile.Bomber = slot.Bomber;
        }

        if (broadcast)
        {
            BC(new SlotBomberPacket(slotIdx, slot.Bomber));
        }

        return true;
    }

    /// <summary>普通 PvP 开局校验：null 可开局，否则返回失败码。</summary>
    public int? ValidateNormalPvpStart()
    {
        if (!IsNormalPvp)
        {
            return null;
        }

        var seated = Enumerable.Range(0, Slots.Length).Where(i => Slots[i].IsProtocolHuman).ToArray();
        if (seated.Length < 2)
        {
            return StartErrNeedMorePlayers;
        }

        if (seated.Any(i => (Slots[i].State & SlotFlag.Chief) == 0 && (Slots[i].State & SlotFlag.Ready) == 0))
        {
            return StartErrNotAllReady;
        }

        if (seated.Select(TeamIdForSlot).Distinct().Count() < 2)
        {
            return StartErrNeedOpponentTeam;
        }

        return null;
    }

    /// <summary>已占用槽数。</summary>
    public int ActiveSlotCount => Slots.Count(s => s.IsOccupied);

    /// <summary>
    /// 应用地图人数上限：优先从高槽裁客户端 AI/服务端 Bot（永不裁真人），裁后封闭。
    /// 返回被裁槽号列表。
    /// </summary>
    public IReadOnlyList<int> ApplyMapPlayerLimit(int mapId, bool broadcast = true)
    {
        AssertInEventLoop();
        var limit = Math.Clamp(MapCatalog.MaxPlayerOf(mapId), 1, Slots.Length);
        var overflow = Slots.Count(s => s.IsOccupied) - limit;
        if (overflow <= 0)
        {
            return Array.Empty<int>();
        }

        var removable = new List<int>();
        var packets = new List<OutboundPacket>();
        for (var i = Slots.Length - 1; i >= 0 && removable.Count < overflow; i--)
        {
            var slot = Slots[i];
            switch (slot.Occupant)
            {
                case SlotOccupant.ClientAi:
                    packets.Add(new PracticeSlotReadyPacket(i, 1));
                    packets.Add(new PracticeSetSlotAiPacket(i, IsAi: false));
                    break;
                case SlotOccupant.ServerBot bot:
                    packets.Add(new RemovePlayerPacket(i, bot.Profile.UserId));
                    packets.Add(new PracticeSlotReadyPacket(i, 1));
                    break;
                default:
                    continue;
            }

            slot.Clear();
            slot.State = SlotFlag.Closed;
            slot.Bomber = 0;
            slot.Color = 0;
            removable.Add(i);
        }

        if (broadcast && packets.Count > 0)
        {
            BC(packets.ToArray());
        }

        if (removable.Count > 0)
        {
            this.SyncLobby();
        }

        return removable;
    }

    /// <summary>
    /// 开局：组装 BattleSession 并接线怪物控制器/Bot 驱动/UDP，广播与结算回调回本房。
    /// </summary>
    public BattleSession StartGame(
        int? loadedMapId = null,
        IReadOnlyDictionary<int, (int X, int Y)>? spawnPixels = null,
        int? randomSeed = null,
        int channelGrade = 0,
        int? gameClockBaseMs = null)
    {
        AssertInEventLoop();
        Battle?.Destroy();
        Battle = null;
        var mapId = loadedMapId ?? MapId;
        ActiveMapId = mapId;
        var spawns = spawnPixels ?? new Dictionary<int, (int, int)>();

        var initialSlots = new BattleSlotInit[Slots.Length];
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            BattleActor actor = slot.Occupant switch
            {
                SlotOccupant.Human human => new BattleActor.Human(human.UserId),
                SlotOccupant.ServerBot bot => new BattleActor.ServerBot(bot.Profile.UserId, bot.BrainId),
                SlotOccupant.ClientAi ai => new BattleActor.ClientAi(ai.Level),
                _ => new BattleActor.None(),
            };
            var hasSpawn = spawns.TryGetValue(i, out var spawn);
            initialSlots[i] = new BattleSlotInit(
                SlotId: i,
                Actor: actor,
                TeamId: TeamIdForSlot(i),
                BomberId: slot.Bomber,
                SpawnPosX: hasSpawn ? spawn.X : -1,
                SpawnPosY: hasSpawn ? spawn.Y : -1);
        }

        var monsterStage = IsMonsterMode ? MapCatalog.MonsterStageOf(mapId) : null;
        var sessionConfig = BattleConfig;
        if (monsterStage is not null && sessionConfig.Sim.MatchTimeoutMs == 180_000L)
        {
            sessionConfig = sessionConfig with
            {
                Sim = sessionConfig.Sim with { MatchTimeoutMs = monsterStage.PlayTimeMs },
            };
        }

        var hasServerBot = Slots.Any(s => s.Occupant is SlotOccupant.ServerBot);
        if (hasServerBot)
        {
            Game.BattleUdp?.ResetBattleLogFlags();
        }

        var battle = new BattleSession(
            game: Game,
            config: sessionConfig,
            contextSlot: IsMonsterMode ? BattleContext.Monster : BattleContext.Normal,
            mapId: mapId,
            randomSeed: randomSeed ?? Random.Shared.Next(0x7FFFFFFF),
            channelGrade: channelGrade,
            gameClockBaseMs: gameClockBaseMs ?? BattleSession.ServerClockMs(),
            isPracticeMode: Mode == RoomMode.Practice,
            initialSlots: initialSlots,
            broadcastAll: packets => BC(packets),
            clientsProvider: () => UniqueClients,
            hostClientProvider: () =>
                Slots[ChiefSlotIndex()].HumanClient ?? UniqueClients.FirstOrDefault(),
            resultSlotsProvider: ResultSlotSnapshots,
            onMatchFinished: SettleMatch,
            onReturnToRoom: _ => BackToRoom());

        if (monsterStage is not null)
        {
            battle.Monster = new MonsterBattleController(
                battle,
                mapId,
                monsterStage,
                chiefSlotProvider: ChiefSlotIndex,
                resolveHumanSlotProvider: ResolveHumanSlot,
                onBoardChanged: next => ActiveMapId = next.MapId);
        }

        if (hasServerBot)
        {
            battle.BotRunner = new BotBattleRunner(
                battle,
                mapId,
                spawns.ToDictionary(kv => kv.Key, kv => (kv.Value.X, kv.Value.Y)),
                sendProbe: slotId => Game.BattleUdp?.SendProbeToRoom(this, slotId),
                sendMove: (slotId, userId, posX, posY, action, seq) =>
                    Game.BattleUdp?.SendBotMoveToRoom(this, slotId, userId, posX, posY, action, seq),
                debugMode: Game.Config.DebugMode,
                logInfo: msg => Game.Logger?.LogInformation("{Message}", msg),
                logWarn: msg => Game.Logger?.LogWarning("{Message}", msg),
                logDebug: msg => Game.Logger?.LogDebug("{Message}", msg));
        }

        Battle = battle;
        this.SyncLobby();
        battle.Start();
        Game.Logger?.LogInformation(
            "[Room] 开局 room={Room} mode={Mode} map={Map} slots={Slots}",
            SessionId, Mode, mapId, ActiveSlotCount);
        return battle;
    }

    /// <summary>
    /// 对局结束回房：抢占回房权、销毁对局、刷新准备态并下发回房链；
    /// 无真人或解散标记时整房销毁/回大厅。
    /// </summary>
    public bool BackToRoom(
        bool? sendRoomChain = null,
        IReadOnlyList<int>? slotStates = null,
        int chState = 0,
        bool force = false)
    {
        AssertInEventLoop();
        var chain = sendRoomChain ?? BattleConfig.ReenterRoomAfterBack;
        if (!Slots.Any(s => s.Occupant is SlotOccupant.Human))
        {
            Battle?.Destroy();
            Battle = null;
            Destroy();
            return true;
        }

        if (DissolveAfterBattle)
        {
            DissolveAfterBattle = false;
            Battle?.Destroy();
            Battle = null;
            foreach (var client in UniqueClients)
            {
                client.Stage = (int)ClientStage.Lobby;
                client.Send(new ChangeStagePacket((int)ClientStage.Lobby));
            }

            Destroy();
            return true;
        }

        if (Battle is not null)
        {
            if (!Battle.ClaimBackToRoom(force))
            {
                return false;
            }

            Battle.Destroy();
            Battle = null;
        }
        else if (!force)
        {
            return false;
        }

        this.SyncLobby();

        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            switch (slot.Occupant)
            {
                case SlotOccupant.ServerBot bot:
                    var ready = true;
                    try
                    {
                        var intent = BotBrainRegistry.Create(bot.BrainId).DecideRoom(
                            new BotRoomObservation(i, false, slot.Color, slot.Bomber, MapId));
                        ready = intent.Ready ?? true;
                    }
                    catch (Exception ex)
                    {
                        Game.Logger?.LogWarning(ex, "[Room] Bot 回房 DecideRoom 异常 brain={Brain}", bot.BrainId);
                    }

                    slot.State = ready ? SlotFlag.Ready : 0;
                    break;
                case SlotOccupant.Human:
                    SetSlotReady(i, true, broadcast: false);
                    break;
            }
        }

        var states = slotStates ?? Slots.Take(3).Select(s => s.State).ToArray();
        BC(new BackToRoomPacket(states, chState));
        foreach (var client in UniqueClients)
        {
            client.Stage = (int)ClientStage.Room;
        }

        Game.Logger?.LogInformation("[Room] 回房 room={Room} chain={Chain}", SessionId, chain);
        if (chain)
        {
            foreach (var client in UniqueClients)
            {
                RoomEntryChain.SendRoomEntryChain(client, this, init: false);
                var profile = Game.Players.CurrentPlayer(client);
                client.Send(new UserDynamicInfoValuePacket(0, profile?.Lucci ?? PlayerProfile.DefaultLucci));
            }
        }

        return true;
    }

    /// <summary>向房内全部真人连接广播。</summary>
    public void BC(params OutboundPacket[] packets)
    {
        foreach (var client in UniqueClients)
        {
            client.Send(packets);
        }
    }

    /// <summary>向指定连接下发 8 槽快照（有协议档案发 SetPlayer，否则 SetSlotState）。</summary>
    public void EncodeSlots(ClientSession client)
    {
        var packets = new List<OutboundPacket>(Slots.Length);
        for (var i = 0; i < Slots.Length; i++)
        {
            var profile = Slots[i].ProtocolProfile(Game);
            packets.Add(profile is not null
                ? SetPlayerPacket.FromDomain(i, Slots[i].ToSnapshot(), profile)
                : new SetSlotStatePacket(i, Slots[i].ToSnapshot(),
                    Slots[i].ClientAiOccupant?.Level));
        }

        client.Send(packets.ToArray());
    }

    /// <summary>结算回调：只结算真人槽，同一 userId 只结算一次。</summary>
    public BattleSession.MatchSettlement SettleMatch(BattleSession.MatchOutcome outcome)
    {
        var rewards = new Dictionary<int, BattleSession.SlotReward>();
        var settledUsers = new HashSet<int>();
        var draw = outcome is BattleSession.MatchOutcome.Draw;
        for (var i = 0; i < Slots.Length; i++)
        {
            if (Slots[i].Occupant is not SlotOccupant.Human human)
            {
                continue;
            }

            var teamId = Battle?.SlotState(i)?.TeamId ?? TeamIdForSlot(i);
            var won = outcome is BattleSession.MatchOutcome.TeamWin win && win.TeamId == teamId;
            var expGain = draw ? BattleConfig.DrawExpAfter : won ? BattleConfig.WinExpAfter : BattleConfig.LoseExpAfter;
            var lucciGain = draw ? BattleConfig.DrawLucci : won ? BattleConfig.WinLucci : BattleConfig.LoseLucci;
            var profile = Game.Players.FindByUserId(human.UserId);
            if (profile is null)
            {
                rewards[i] = new BattleSession.SlotReward(0, Math.Clamp(expGain, 0, 999), lucciGain);
                continue;
            }

            var expBefore = Math.Clamp(profile.Exp, 0, 999);
            if (settledUsers.Add(human.UserId))
            {
                Game.Players.SettleMatch(profile, won, draw, expGain, lucciGain);
            }

            rewards[i] = new BattleSession.SlotReward(
                expBefore, Math.Clamp(profile.Exp, 0, 999), lucciGain);
        }

        return new BattleSession.MatchSettlement(rewards);
    }

    /// <summary>结算名册快照（op 150 的 8 槽）。</summary>
    public IReadOnlyList<GameResultSlotSnapshot> ResultSlotSnapshots()
    {
        var result = new GameResultSlotSnapshot[Slots.Length];
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            result[i] = slot.Occupant switch
            {
                SlotOccupant.Human => HumanSnapshot(i, slot.HumanProfile(Game)),
                SlotOccupant.ServerBot bot => new GameResultSlotSnapshot.Human(
                    Level: bot.Profile.Level,
                    Win: bot.Profile.Win,
                    Lose: bot.Profile.Lose,
                    Draw: bot.Profile.Draw,
                    TeamId: TeamIdForSlot(i),
                    ExpBefore: Math.Clamp(bot.Profile.Exp, 0, 999),
                    ExpAfter: Math.Clamp(bot.Profile.Exp, 0, 999),
                    LucciGained: 0),
                SlotOccupant.ClientAi ai => new GameResultSlotSnapshot.Ai(ai.Level, TeamIdForSlot(i)),
                _ => new GameResultSlotSnapshot.EmptySlot(),
            };
        }

        return result;

        GameResultSlotSnapshot HumanSnapshot(int idx, PlayerProfile? profile) =>
            new GameResultSlotSnapshot.Human(
                Level: profile?.Level ?? 5,
                Win: profile?.Win ?? 0,
                Lose: profile?.Lose ?? 0,
                Draw: profile?.Draw ?? 0,
                TeamId: Battle?.SlotState(idx)?.TeamId ?? TeamIdForSlot(idx),
                ExpBefore: Math.Clamp(profile?.Exp ?? 0, 0, 999),
                ExpAfter: Math.Clamp(profile?.Exp ?? 0, 0, 999),
                LucciGained: 0);
    }

    /// <summary>销毁房间：下大厅列表、销毁对局、清槽、注销注册表。</summary>
    public void Destroy()
    {
        AssertInEventLoop();
        Game.LobbyRooms.Remove(this);
        Battle?.Destroy();
        Battle = null;
        foreach (var slot in Slots)
        {
            if (slot.HumanClient is { } client && ReferenceEquals(client.Room, this))
            {
                client.Room = null;
            }

            slot.Clear();
            slot.State = 0;
            slot.Bomber = 0;
            slot.Color = 0;
        }

        if (ReferenceEquals(Game.FindRoom(SessionId), this))
        {
            Game.UnregisterRoom(SessionId);
        }

        if (ReferenceEquals(Game.CurrentRoom, this))
        {
            Game.CurrentRoom = Game.AllRooms().FirstOrDefault(r => !ReferenceEquals(r, this));
        }

        Game.Logger?.LogInformation("[Room] 销毁 room={Room}", SessionId);
    }

    /// <summary>房主离开后是否应整房解散（房主且无其他真人连接）。</summary>
    public bool ShouldDissolveAfter(ClientSession client) =>
        IsOwner(client) && UniqueClients.All(c => ReferenceEquals(c, client));

    // ---- 注册表级操作（原 companion registry/current）----

    /// <summary>
    /// 进入新房间：先销毁 stale 房（无真人，或 creator 是其房主），再注册并设为当前房。
    /// </summary>
    public static Room Enter(GameContext game, Room room, ClientSession? creator = null)
    {
        foreach (var existing in game.AllRooms())
        {
            if (ReferenceEquals(existing, room))
            {
                continue;
            }

            var stale = !existing.Slots.Any(s => s.Occupant is SlotOccupant.Human) ||
                        (creator is not null && existing.IsOwner(creator));
            if (stale)
            {
                existing.Post(existing.Destroy);
            }
        }

        game.RegisterRoom(room);
        game.CurrentRoom = room;
        return room;
    }

    /// <summary>销毁全部房间并清当前房。</summary>
    public static void Leave(GameContext game)
    {
        foreach (var room in game.AllRooms())
        {
            room.Post(room.Destroy);
        }

        game.CurrentRoom = null;
    }

    /// <summary>
    /// 断线离房入口（GameContext.OnSessionDisconnected 接线）：按连接找房，
    /// 房主对局中离开置解散标记，应解散则销毁，否则普通离开。
    /// </summary>
    public static void LeaveIfMember(GameContext game, ClientSession client, bool allowUnbound = false)
    {
        var room = FindRoomOf(game, client) ??
                   (allowUnbound
                       ? game.AllRooms().FirstOrDefault(r => r.UniqueClients.Count == 0)
                       : null);
        if (room is null)
        {
            return;
        }

        room.Post(() =>
        {
            if (!game.AllRooms().Contains(room))
            {
                return;
            }

            if (!room.UniqueClients.Contains(client) && !allowUnbound)
            {
                room.Destroy();
                return;
            }

            if (room.Battle is not null && room.IsOwner(client))
            {
                room.DissolveAfterBattle = true;
                room.LeaveMember(client);
            }
            else if (room.ShouldDissolveAfter(client))
            {
                room.Destroy();
            }
            else
            {
                room.LeaveMember(client);
            }
        });
    }

    /// <summary>主动回大厅离房（与断线同语义，但连接仍在线）。</summary>
    public static void LeaveToLobby(GameContext game, ClientSession client)
    {
        var room = FindRoomOf(game, client);
        if (room is null)
        {
            return;
        }

        room.Post(() =>
        {
            if (!game.AllRooms().Contains(room))
            {
                return;
            }

            if (room.Battle is not null && room.IsOwner(client))
            {
                room.DissolveAfterBattle = true;
                room.LeaveMember(client);
            }
            else if (room.ShouldDissolveAfter(client))
            {
                room.Destroy();
            }
            else
            {
                room.LeaveMember(client);
            }
        });
    }

    private static Room? FindRoomOf(GameContext game, ClientSession client) =>
        client.Room as Room ??
        game.AllRooms().FirstOrDefault(r => r.Slots.Any(s => ReferenceEquals(s.HumanClient, client)));

    /// <summary>NPC 槽默认角色（槽 4 起 20..23）。</summary>
    public static int NpcDefaultBomberForSlot(int slot) => 20 + Math.Max(slot - 4, 0);

    /// <summary>是否为对局 NPC 角色区间 20..25。</summary>
    public static bool IsBattleNpcBomber(int bomber) => bomber is >= 20 and <= 25;

    /// <summary>对手默认颜色（房主 0 色时对手 3 色，反之 0）。</summary>
    public static int DefaultOpponentColor(int chiefColor) => chiefColor == 0 ? 3 : 0;

    /// <summary>怪物模式默认地图：优先 MonPen01，否则第一个带怪物关卡的图。</summary>
    public static MapRef? DefaultMonsterMap()
    {
        var preferred = MapCatalog.RefByName("MonPen01");
        if (preferred is not null && MapCatalog.MonsterStageOf(preferred.MapId) is not null)
        {
            return preferred;
        }

        return MapCatalog.Refs.FirstOrDefault(r => MapCatalog.MonsterStageOf(r.MapId) is not null);
    }
}
