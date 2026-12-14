using System.Buffers;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Protocol;

/// <summary>显式注册表：命名映射、冲突检测、未定义 fail-fast、分发隔离。</summary>
public class PacketRegistryTest
{
    private sealed record ChannelsStateRequest(int Value) : IInboundPacket<ChannelsStateRequest>
    {
        public static ChannelsStateRequest Parse(ref PacketReader reader) => new(reader.ReadByte());
    }

    private sealed class ChannelsStateHandler : IPacketHandler<ChannelsStateRequest>
    {
        public int LastValue = -1;
        public void Handle(ClientSession session, ChannelsStateRequest request) => LastValue = request.Value;
    }

    private sealed record BoomRequest : IInboundPacket<BoomRequest>
    {
        public static BoomRequest Parse(ref PacketReader reader) => new();
    }

    private sealed class BoomHandler : IPacketHandler<BoomRequest>
    {
        public void Handle(ClientSession session, BoomRequest request) =>
            throw new InvalidOperationException("boom");
    }

    private static OpcodeTable Table() => OpcodeTable.FromMaps(
        new Dictionary<string, int> { ["ChannelsStateReq"] = 15, ["Boom"] = 99 },
        new Dictionary<string, int> { ["SessionInfoResult"] = 4, ["UserSimpleInfoResult"] = 4 });

    [Fact]
    public void NamingMappingResolvesRequestToReq()
    {
        var registry = new PacketRegistry(Table());
        registry.RegisterHandler(new ChannelsStateHandler());
        Assert.True(registry.TryGetHandler(15, out var name, out _));
        Assert.Equal("ChannelsStateReq", name);
        Assert.Equal(["Boom"], registry.UnregisteredReceiveNames());
    }

    [Fact]
    public void DuplicateHandlerRegistrationConflicts()
    {
        var registry = new PacketRegistry(Table());
        registry.RegisterHandler(new ChannelsStateHandler());
        Assert.Throws<InvalidOperationException>(
            () => registry.RegisterHandler(new ChannelsStateHandler()));
    }

    [Fact]
    public void UndefinedNameFailsFast()
    {
        var registry = new PacketRegistry(Table());
        Assert.Throws<InvalidOperationException>(
            () => registry.RegisterHandler(new ChannelsStateHandler(), "NoSuchName"));
    }

    [Fact]
    public void DispatchParsesAndHandlesAndIsolatesErrors()
    {
        var registry = new PacketRegistry(Table());
        var handler = new ChannelsStateHandler();
        registry.RegisterHandler(handler);
        registry.RegisterHandler(new BoomHandler(), "Boom");
        using var executor = new GameExecutor();
        var game = new GameContext(new AppConfig(), executor, registry);
        var dispatcher = new PacketDispatcher(registry);
        var session = new TestClientSession(game, registry.GetSendOpcode);

        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteUInt16(15);
        writer.WriteByte(7);
        dispatcher.Dispatch(session, buffer.WrittenSpan);
        Assert.Equal(7, handler.LastValue);
        Assert.True(session.IsConnected);

        // handler 异常隔离：断开该连接，进程/分发器继续可用
        var boomBuffer = new ArrayBufferWriter<byte>();
        var boomWriter = new PacketWriter(boomBuffer);
        boomWriter.WriteUInt16(99);
        dispatcher.Dispatch(session, boomBuffer.WrittenSpan);
        Assert.False(session.IsConnected);
        Assert.Equal(1, dispatcher.ErrorCount);
    }

    [Fact]
    public void GameExecutorSerializesAndSchedules()
    {
        using var executor = new GameExecutor();
        var order = new List<int>();
        using var done = new ManualResetEventSlim();
        executor.Post(() => order.Add(1));
        executor.Post(() => order.Add(2));
        using var scheduled = executor.Schedule(TimeSpan.FromMilliseconds(10), () =>
        {
            order.Add(3);
            done.Set();
        });
        Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal([1, 2, 3], order);

        // 取消的调度不执行
        var cancelledRan = false;
        var handle = executor.Schedule(TimeSpan.FromMilliseconds(20), () => cancelledRan = true);
        handle.Dispose();
        Thread.Sleep(80);
        Assert.False(cancelledRan);
    }
}
