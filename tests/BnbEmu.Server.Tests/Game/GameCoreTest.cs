// Game 核心（Room/BattleSession/MonsterBattleController/大厅状态/聊天调试）单元测试。
// 对应源 RoomLifecycleTest/MultiRoomLifecycleTest/BattleSessionLifecycleTest/
// MonsterBattleTest/GameOverTest/LobbyPeriodicPushTest 的核心状态机断言，
// handler 层流程已由 Handlers 测试覆盖，此处只测领域状态机本身。
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

public sealed class GameCoreTest : IDisposable
{
    private readonly GameExecutor _executor = new();
    private readonly InMemoryPlayerRepository _repo = new();
    private readonly PlayerService _players;
    private readonly GameContext _game;

    public GameCoreTest()
    {
        _players = new PlayerService(_repo);
        var registry = new PacketRegistry(OpcodeTable.FromMaps(
            new Dictionary<string, int>(), new Dictionary<string, int>()));
        _game = new GameContext(new AppConfig(), _executor, registry);
        _game.WireGameServices(_players, new MarketService(new InMemoryMarketListingStore(), _repo));
    }

    public void Dispose() => _executor.Stop(TimeSpan.FromSeconds(2));

    // 在游戏线程同步执行并传播异常/返回值。
    private T OnGame<T>(Func<T> action)
    {
        T? result = default;
        Exception? error = null;
        using var done = new ManualResetEventSlim();
        _executor.Post(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "游戏线程执行超时");
        if (error is not null)
        {
            throw error;
        }

        return result!;
    }

    private void OnGame(Action action) => OnGame(() =>
    {
        action();
        return true;
    });

    private (TestClientSession Session, PlayerProfile Profile) NewPlayer(int userId, string name)
    {
        var profile = _players.BindConnection(userId, name);
        var session = new TestClientSession(_game) { PlayerId = profile.UserId };
        _game.RegisterSession(session);
        return (session, profile);
    }

    private Room NewRoom(TestClientSession session, PlayerProfile profile, int sessionType, int sessionMode = 0)
    {
        return OnGame(() =>
        {
            var room = new Room(_game) { SessionType = sessionType, SessionMode = sessionMode };
            room.InitializeLayout(profile, session);
            Room.Enter(_game, room, session);
            return room;
        });
    }

    [Fact]
    public void PracticeLayoutSeatsChiefAndClientAi()
    {
        var (session, profile) = NewPlayer(1001, "alice");
        var room = NewRoom(session, profile, SessionKind.Practice);

        Assert.Equal(RoomMode.Practice, room.Mode);
        Assert.IsType<SlotOccupant.Human>(room.Slots[0].Occupant);
        Assert.True((room.Slots[0].State & SlotFlag.Chief) != 0);
        for (var i = 1; i < 8; i++)
        {
            Assert.IsType<SlotOccupant.ClientAi>(room.Slots[i].Occupant);
            Assert.Equal((int)CharacterType.Boz, room.Slots[i].Bomber);
        }

        Assert.Equal(GameResultPacket.WinnerTeamAi, room.TeamIdForSlot(1));
        Assert.Equal(GameResultPacket.WinnerTeamHuman, room.TeamIdForSlot(0));
    }

    [Fact]
    public void NormalPvpLayoutAutoFillsServerBotsAndValidatesStart()
    {
        var (session, profile) = NewPlayer(1002, "bob");
        var room = NewRoom(session, profile, SessionKind.Normal, sessionMode: 1);

        Assert.Equal(RoomMode.NormalPvp, room.Mode);
        var bots = room.Slots.Count(s => s.Occupant is SlotOccupant.ServerBot);
        Assert.Equal(_game.Config.Room.AutoBotCount, bots);
        // Bot 默认对手色 + ready，开局校验应通过
        Assert.Null(room.ValidateNormalPvpStart());
    }

    [Fact]
    public void JoinHumanAndChiefHandoverOnLeave()
    {
        var (s1, p1) = NewPlayer(1003, "carol");
        var (s2, p2) = NewPlayer(1004, "dave");
        var room = NewRoom(s1, p1, SessionKind.Normal, sessionMode: 1);
        // 清掉自动 Bot 腾位
        OnGame(() =>
        {
            for (var i = 1; i < 8; i++)
            {
                room.RemoveServerBot(i, broadcast: false);
            }
        });

        var joined = OnGame(() => room.JoinHuman(p2, s2));
        Assert.NotNull(joined);
        Assert.Single(joined!);
        Assert.True(room.IsOwner(s1));

        OnGame(() => room.LeaveMember(s1));
        Assert.DoesNotContain(room.Slots, s => ReferenceEquals(s.HumanClient, s1));
        var chief = room.ChiefSlotIndex();
        Assert.True(ReferenceEquals(room.Slots[chief].HumanClient, s2));
        Assert.Contains(s2.SentPackets, p => p is RemovePlayerPacket);
    }

    [Fact]
    public void LeaveMemberDestroysRoomWhenNoHumanRemains()
    {
        var (session, profile) = NewPlayer(1005, "erin");
        var room = NewRoom(session, profile, SessionKind.Practice);
        Assert.Contains(room, _game.AllRooms());

        OnGame(() => room.LeaveMember(session));
        Assert.DoesNotContain(room, _game.AllRooms());
        Assert.Null(session.Room);
    }

    [Fact]
    public void LobbyRoomsPublishUpdateRemoveBroadcasts()
    {
        var (lobby, _) = NewPlayer(1006, "frank");
        lobby.Stage = (int)ClientStage.Lobby;
        var (session, profile) = NewPlayer(1007, "grace");
        var room = NewRoom(session, profile, SessionKind.Normal, sessionMode: 1);
        room.Name = "test-room";

        OnGame(() =>
        {
            var id = _game.LobbyRooms.AllocateSessionId();
            room.SessionId = id;
            _game.RegisterRoom(room);
            _game.LobbyRooms.Publish(room, room.ToRoomEntry(profile.UserId), creator: session);
        });
        Assert.True(_game.LobbyRooms.Contains(room.SessionId));
        Assert.Contains(lobby.SentPackets, p => p is RoomListUpdatePacket u && u.Adds is { Count: 1 });

        lobby.ClearSent();
        OnGame(() =>
        {
            room.Name = "renamed";
            room.SyncLobby();
        });
        Assert.Contains(lobby.SentPackets, p => p is RoomListUpdatePacket u && u.Updates is { Count: 1 });

        OnGame(() => room.Destroy());
        Assert.False(_game.LobbyRooms.Contains(room.SessionId));
    }

    [Fact]
    public void LobbyPeriodicPushSendsRosterAndRoomList()
    {
        var (lobby, _) = NewPlayer(1008, "heidi");
        lobby.Stage = (int)ClientStage.Lobby;

        OnGame(() => _game.LobbyPush.PushOnce());

        Assert.Contains(lobby.SentPackets, p => p is SessionListPacket);
        Assert.Contains(lobby.SentPackets, p => p is JoinSessionResultPacket);
        Assert.Contains(lobby.SentPackets, p => p is RoomListPacket);
        Assert.Contains(lobby.SentPackets, p => p is RoomListUpdatePacket);
    }

    [Fact]
    public void StartGameCreatesBattleAndBackToRoomRestores()
    {
        var (session, profile) = NewPlayer(1009, "ivan");
        var room = NewRoom(session, profile, SessionKind.Practice);

        var battle = OnGame(() => room.StartGame(randomSeed: 42));
        Assert.NotNull(room.Battle);
        Assert.False(battle.IsDestroyed);
        Assert.Equal(8, battle.ActiveSlotCount);

        var back = OnGame(() => room.BackToRoom(sendRoomChain: false, force: true));
        Assert.True(back);
        Assert.Null(room.Battle);
        Assert.Contains(session.SentPackets, p => p is BackToRoomPacket);
        // 二次回房无对局且非 force 应拒绝
        Assert.False(OnGame(() => room.BackToRoom(sendRoomChain: false)));
    }

    [Fact]
    public void BattleSessionDeathListAndDestroy()
    {
        var (session, profile) = NewPlayer(1010, "judy");
        var room = NewRoom(session, profile, SessionKind.Practice);
        var battle = OnGame(() => room.StartGame(randomSeed: 7));
        session.ClearSent();

        OnGame(() => battle.BroadcastDeathList([1], debug: true));
        Assert.Contains(session.SentPackets, p => p is BomberDeathListPacket);

        OnGame(() => battle.Destroy());
        Assert.True(battle.IsDestroyed);
    }

    [Fact]
    public void MonsterRoomGrantsInitialControl()
    {
        var (session, profile) = NewPlayer(1011, "karl");
        var room = NewRoom(session, profile, SessionKind.Monster);
        var monsterMap = Room.DefaultMonsterMap();
        Assert.NotNull(monsterMap);
        room.MapId = monsterMap!.MapId;
        room.ThemeId = monsterMap.ThemeId;

        var battle = OnGame(() => room.StartGame(randomSeed: 3));
        Assert.NotNull(battle.Monster);
        var packets = OnGame(() => battle.Monster!.GrantInitialControlPackets());
        Assert.True(packets.Count > 0);
        Assert.All(packets, p => Assert.IsType<MonsterControlPacket>(p));
        // 幂等：第二次不再授权
        Assert.Empty(OnGame(() => battle.Monster!.GrantInitialControlPackets()));
    }

    [Fact]
    public void ChatDebugHelpAndUnknownAndChar()
    {
        var (session, profile) = NewPlayer(1012, "lara");
        var room = NewRoom(session, profile, SessionKind.Practice);
        session.Stage = (int)ClientStage.Room;
        session.ClearSent();

        Assert.True(OnGame(() => ChatDebugCommands.Dispatch(_game, session, "!help")));
        Assert.Contains(session.SentPackets, p => p is ChatMessagePacket);

        session.ClearSent();
        Assert.True(OnGame(() => ChatDebugCommands.Dispatch(_game, session, "!nosuchcmd")));
        Assert.Contains(session.SentPackets,
            p => p is ChatMessagePacket c && c.Text.Contains("Unknown command"));

        Assert.False(OnGame(() => ChatDebugCommands.Dispatch(_game, session, "hello")));
        Assert.False(OnGame(() => ChatDebugCommands.Dispatch(_game, session, "/help")));

        session.ClearSent();
        Assert.True(OnGame(() => ChatDebugCommands.Dispatch(_game, session, "!char 5")));
        Assert.Equal(5, profile.Bomber);
        Assert.Equal(5, room.Slots[0].Bomber);
        Assert.Contains(session.SentPackets, p => p is SlotBomberPacket);
    }

    [Fact]
    public void RoomEntryChainAndJoinFlow()
    {
        var (s1, p1) = NewPlayer(1013, "mike");
        var (s2, p2) = NewPlayer(1014, "nina");
        var room = NewRoom(s1, p1, SessionKind.Normal, sessionMode: 1);
        OnGame(() =>
        {
            for (var i = 1; i < 8; i++)
            {
                room.RemoveServerBot(i, broadcast: false);
            }
        });
        s1.ClearSent();
        s2.ClearSent();

        var joined = OnGame(() => RoomJoin.JoinRoomAndSendEntryChain(
            s2, room, p2, 1, [], new EnterSessionResultPacket(room.SessionId, room.SessionType)));
        Assert.NotNull(joined);
        Assert.Equal((int)ClientStage.Room, s2.Stage);
        Assert.Contains(s2.SentPackets, p => p is RoomListPacket);
        Assert.Contains(s2.SentPackets, p => p is EnterSessionResultPacket);
        Assert.Contains(s2.SentPackets, p => p is WelcomeNoticePacket);
        // 原成员收到新成员同步包
        Assert.Contains(s1.SentPackets, p => p is SetPlayerPacket);
    }

    [Fact]
    public void SettleMatchRewardsHumanOncePerUser()
    {
        var (session, profile) = NewPlayer(1015, "olga");
        var room = NewRoom(session, profile, SessionKind.Practice);
        var expBefore = profile.Exp;
        var lucciBefore = profile.Lucci;

        var settlement = OnGame(() => room.SettleMatch(
            new BattleSession.MatchOutcome.TeamWin(GameResultPacket.WinnerTeamHuman)));
        Assert.True(settlement.SlotRewards.ContainsKey(0));
        Assert.True(profile.Exp > expBefore || profile.Lucci > lucciBefore);
    }

    [Fact]
    public void MapPlayerLimitTrimsAiFromHighSlots()
    {
        var (session, profile) = NewPlayer(1016, "pete");
        var room = NewRoom(session, profile, SessionKind.Practice);
        // 找一张 maxPlayer < 8 的图
        var small = MapCatalog.Refs.FirstOrDefault(r => MapCatalog.MaxPlayerOf(r.MapId) < 8);
        Assert.NotNull(small);

        var trimmed = OnGame(() => room.ApplyMapPlayerLimit(small!.MapId, broadcast: false));
        Assert.True(trimmed.Count > 0);
        Assert.All(trimmed, i => Assert.True(i >= 1));
        Assert.IsType<SlotOccupant.Human>(room.Slots[0].Occupant);
        Assert.True(room.ActiveSlotCount <= MapCatalog.MaxPlayerOf(small.MapId));
    }
}
