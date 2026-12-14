// Bot 在线房间测试装配：对照原 Kotlin 测试的 EmbeddedChannel + ClientSocket + Room.current，
// 收敛为内存仓储 + GameContext + TestClientSession（记录已发包实体）。
// 全部状态变更经 GameExecutor 单线程串行执行，与生产分发路径一致；
// 手动 tick 前先排空开局 posted tick，避免真实时钟 tick 与虚拟时钟手动 tick 竞态。
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Handlers.Lobby;
using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Game;

// 脚本化 Bot 大脑（对应原版匿名 object : BotBrain，决策逻辑走 lambda 闭包）。
internal sealed class ScriptedBrain(string id, Func<BattleObservationView, BotBattleIntent> decide) : BotBrain
{
    public string Id { get; } = id;

    public BotBattleIntent DecideBattle(BattleObservationView obs) => decide(obs);
}

internal sealed class BotRoomContext : IDisposable
{
    private readonly GameExecutor _executor = new();

    // autoBotCount 对应原 ServerConfig.overrideRoom(RoomConfig(autoBotCount = N))：
    // 多数用例手工管理槽位传 0；Patrit14 推箱用例依赖建房自动补 3 名 tactical Bot 传 3。
    // 结算缓冲清零且关闭自动回房，对应原 room.battleConfig 的 gameOverDelayMs=0 / resultReturnDelayMs=-1。
    public BotRoomContext(int autoBotCount = 0, int userId = 87215, string charName = "Host")
    {
        Repo = new InMemoryPlayerRepository();
        Players = new PlayerService(Repo);
        var config = new AppConfig
        {
            Room = new RoomConfig { AutoBotCount = autoBotCount },
            Battle = new BattleConfig
            {
                Sim = BattleConfig.DefaultOnlineSimConfig() with { GameOverDelayMs = 0L },
                ResultReturnDelayMs = -1L,
            },
        };
        var registry = new PacketRegistry(OpcodeTable.FromMaps(
            new Dictionary<string, int>(), new Dictionary<string, int>()));
        Game = new GameContext(config, _executor, registry);
        Game.WireGameServices(Players, new MarketService(new InMemoryMarketListingStore(), Repo));
        Profile = Players.BindConnection(userId, charName);
        Session = new TestClientSession(Game) { PlayerId = Profile.UserId };
        Game.RegisterSession(Session);
    }

    public InMemoryPlayerRepository Repo { get; }
    public PlayerService Players { get; }
    public GameContext Game { get; }
    public PlayerProfile Profile { get; }
    public TestClientSession Session { get; }

    // 在游戏线程同步执行并传播异常/返回值（原 EmbeddedChannel 事件循环直调的对应物）。
    public T OnGame<T>(Func<T> action)
    {
        if (_executor.IsOnGameThread)
        {
            return action();
        }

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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return result!;
    }

    public void OnGame(Action action) => OnGame(() =>
    {
        action();
        return true;
    });

    // 排空已投递的游戏线程动作（开局 posted tick / 0ms 结算调度等）。
    public void FlushGameThread() => OnGame(() => { });

    // 等待定时调度（结算/水泡到期 tick）完成，原 advanceTimeBy + runPendingTasks 的对应物。
    public static void WaitUntil(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(10);
        }

        Assert.Fail($"等待超时: {because}");
    }

    // 取走并清空已发包实体（原 drainPackets，按实体类型断言代替 opcode 字节解码）。
    public IReadOnlyList<OutboundPacket> Drain() => OnGame(() =>
    {
        var packets = Session.SentPackets.ToArray();
        Session.ClearSent();
        return (IReadOnlyList<OutboundPacket>)packets;
    });

    // 经真实 CreateSessionHandler 建普通 PvP 房（mode=1, sessionType=0）。
    public Room CreateNormalPvpRoom(string name = "PvP Bot Room")
    {
        OnGame(() => new CreateSessionHandler(Game).Handle(Session,
            new CreateSessionRequest(name, "", Mode: 1, Bombers: [0], SessionType: 0, RuleId: 0)));
        var room = Session.Room as Room;
        Assert.NotNull(room);
        return room!;
    }

    // 经真实 StartGameHandler 发开局请求（原 sendStartGame 的字段序）。
    public void SendStartGame(int mapId = 176, int themeId = 29) =>
        OnGame(() => new StartGameHandler(Game).Handle(Session,
            new StartGameRequest(mapId, themeId, SubType: 0, RoomSelectedMapId: mapId,
                IsCustomMap: 0, FileCheckType: 1, MapCrc32: 0, EventParam: 0)));

    // 在游戏线程同步调用 handler（等价生产分发路径）。
    public void Handle<TRequest>(IPacketHandler<TRequest> handler, TRequest request)
        where TRequest : IInboundPacket<TRequest> =>
        OnGame(() => handler.Handle(Session, request));

    // 开局并立即停掉真实时钟主循环，排空 posted tick 后交回手动虚拟时钟驱动。
    // 自动挂载的 BotBattleRunner 一并摘除，测试随后装自己的 runner 并 Init(虚拟 t0)。
    public BattleSession StartBattleStopped(
        Room room,
        int mapId,
        IReadOnlyDictionary<int, (int X, int Y)>? spawnPixels = null,
        int? randomSeed = null)
    {
        var battle = OnGame(() =>
        {
            var started = room.StartGame(
                loadedMapId: mapId, spawnPixels: spawnPixels, randomSeed: randomSeed);
            started.StopSimulation();
            started.BotRunner = null;
            return started;
        });
        FlushGameThread();
        return battle;
    }

    // 装手动 BotBattleRunner（sendProbe/sendMove 由测试捕获），Init 到虚拟 t0。
    public BotBattleRunner InstallRunner(
        BattleSession battle,
        int mapId,
        IReadOnlyDictionary<int, (int X, int Y)> spawnPixels,
        long t0,
        Action<int>? sendProbe = null,
        Action<int, int, int, int, int, int>? sendMove = null,
        long? introFallbackTimeoutMs = null)
    {
        var runner = new BotBattleRunner(
            battle,
            mapId,
            spawnPixels,
            sendProbe: sendProbe ?? (_ => { }),
            sendMove: sendMove ?? ((_, _, _, _, _, _) => { }),
            introFallbackTimeoutMs: introFallbackTimeoutMs ?? BotBattleRunner.DefaultIntroFallbackTimeoutMs);
        OnGame(() =>
        {
            battle.BotRunner = runner;
            runner.Init(t0);
        });
        return runner;
    }

    // 手动推进一帧 Bot 驱动（在游戏线程执行，广播断言与生产路径一致）。
    public void Tick(BotBattleRunner runner, long nowMs, long dtMs = 30L) =>
        OnGame(() => runner.Tick(nowMs, dtMs));

    // 按原 encodeReq 字段序构造入站包体并走真实 Parse（混淆编码与线上一致）。
    public static TRequest ParseRequest<TRequest>(Action<PacketWriter> build)
        where TRequest : IInboundPacket<TRequest>
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        build(writer);
        var reader = new PacketReader(buffer.WrittenSpan);
        return TRequest.Parse(ref reader);
    }

    public void Dispose() => _executor.Stop(TimeSpan.FromSeconds(2));
}
