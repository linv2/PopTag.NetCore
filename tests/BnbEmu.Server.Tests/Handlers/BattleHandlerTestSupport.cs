using Microsoft.Extensions.DependencyInjection;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 激战/杂项 handler 测试装配：真实 opcode 表 + RegisterBattle 全量注册，
// 内存仓储绑定一名在线玩家（市场 handler 需要档案），会话记录已发包实体。
// 对照原 EmbeddedChannel + handlerArray 直调 handle(cs)。
internal sealed class BattleHandlerTestContext : IDisposable
{
    private readonly GameExecutor _executor = new();
    private readonly ServiceProvider _services = new ServiceCollection().BuildServiceProvider();

    public BattleHandlerTestContext()
    {
        Registry = new PacketRegistry(OpcodeTable.LoadFromDataDirectory());
        Game = new GameContext(new AppConfig(), _executor, Registry);
        var repo = new InMemoryPlayerRepository();
        var players = new PlayerService(repo);
        Game.WireGameServices(players, new MarketService(new InMemoryMarketListingStore(), repo));
        var profile = players.BindConnection(91002, "Tester");
        Session = new TestClientSession(Game) { PlayerId = profile.UserId };
        Game.RegisterSession(Session);
        HandlerRegistration.RegisterBattle(Registry, Game, _services);
    }

    public PacketRegistry Registry { get; }
    public GameContext Game { get; }
    public TestClientSession Session { get; }

    // 按 opcode 分发一包（包体不含 opcode 头），与线上 PacketDispatcher 同路径。
    public void Dispatch(int opcode, byte[] payload)
    {
        Assert.True(Registry.TryGetHandler(opcode, out _, out var dispatch),
            $"opcode {opcode} 未注册");
        var reader = new PacketReader(payload, opcode);
        dispatch!(Session, ref reader);
    }

    public void Dispose()
    {
        _executor.Stop(TimeSpan.FromSeconds(2));
        _services.Dispose();
    }
}
