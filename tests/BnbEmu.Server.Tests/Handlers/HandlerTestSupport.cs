using System.Buffers;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;
using Xunit;

// xUnit 默认并行跑测试类；handler 测试共用进程级数据目录/目录缓存，串行更稳。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BnbEmu.Server.Tests.Handlers;

// handler 测试装配：内存仓储 + 真实 PlayerService/MarketService + GameContext，
// 会话用 TestClientSession 记录已发包实体（对照原 EmbeddedChannel + ClientSocket）。
internal sealed class HandlerTestContext : IDisposable
{
    private readonly GameExecutor _executor = new();

    public HandlerTestContext(AppConfig? config = null)
    {
        Repo = new InMemoryPlayerRepository();
        Players = new PlayerService(Repo);
        var registry = new PacketRegistry(OpcodeTable.FromMaps(
            new Dictionary<string, int>(), new Dictionary<string, int>()));
        Game = new GameContext(config ?? new AppConfig(), _executor, registry);
        Game.WireGameServices(Players, new MarketService(new InMemoryMarketListingStore(), Repo));
    }

    public InMemoryPlayerRepository Repo { get; }
    public PlayerService Players { get; }
    public GameContext Game { get; }

    // 新建已绑定档案并登记在线的测试会话。
    public TestClientSession NewSession(int userId, string charName)
    {
        var profile = Players.BindConnection(userId, charName);
        var session = new TestClientSession(Game) { PlayerId = profile.UserId };
        Game.RegisterSession(session);
        return session;
    }

    public PlayerProfile ProfileOf(TestClientSession session) =>
        Players.CurrentPlayer(session)!;

    // 在游戏逻辑线程同步执行（生产路径 PacketDispatcher 即如此投递；
    // 房间状态断言 AssertInEventLoop 要求 handler 不得在测试线程直调）。
    public void OnGameThread(Action action)
    {
        if (_executor.IsOnGameThread)
        {
            action();
            return;
        }

        Exception? error = null;
        using var done = new ManualResetEventSlim();
        _executor.Post(() =>
        {
            try
            {
                action();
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "游戏线程动作超时");
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    // 在游戏线程同步调用 handler（等价生产分发路径）。
    public void Handle<TRequest>(
        BnbEmu.Server.Protocol.IPacketHandler<TRequest> handler,
        TestClientSession session,
        TRequest request)
        where TRequest : BnbEmu.Server.Protocol.IInboundPacket<TRequest> =>
        OnGameThread(() => handler.Handle(session, request));

    // 等待房间 Post 等异步动作完成（原 EmbeddedChannel.runPendingTasks 的对应物）。
    public static void WaitUntil(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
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

    public void Dispose() => _executor.Stop(TimeSpan.FromSeconds(2));
}

internal static class Payloads
{
    public static byte[] Hex(string hex) =>
        hex.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Convert.ToByte(s, 16))
            .ToArray();

    public static byte[] Build(Action<PacketWriter> build)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        build(writer);
        return buffer.WrittenSpan.ToArray();
    }

    public static TRequest Parse<TRequest>(byte[] payload)
        where TRequest : IInboundPacket<TRequest>
    {
        var reader = new PacketReader(payload);
        var request = TRequest.Parse(ref reader);
        Assert.Equal(0, reader.Remaining);
        return request;
    }

    public static TRequest ParsePartial<TRequest>(byte[] payload)
        where TRequest : IInboundPacket<TRequest>
    {
        var reader = new PacketReader(payload);
        return TRequest.Parse(ref reader);
    }
}
