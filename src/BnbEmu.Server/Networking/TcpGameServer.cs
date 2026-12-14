using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Networking;

/// <summary>
/// 游戏 TCP 服务（对照原 NettyServer.startTcpServers + Codec.Decoder + ClientSocket）：
/// 3838 english（banner Ver=18）与 3848 china（banner Ver=63）双端口监听；
/// 每连接先发明文 banner，再按 EN 帧格式解码，业务分发投递到 GameExecutor 串行执行；
/// headerCode/CRC 错误断开该连接（原版语义），异常包/超长缓冲有上限防护。
/// </summary>
public sealed class TcpGameServer : IHostedService, IDisposable
{
    /// <summary>单连接接收缓冲上限：C→S 帧最大 260B，攒到此数仍解不出帧视为异常流，断开。</summary>
    private const int MaxReceiveBufferBytes = 64 * 1024;

    private readonly GameContext _game;
    private readonly PacketDispatcher _dispatcher;
    private readonly ILogger<TcpGameServer>? _logger;
    private readonly (int Port, int Version)[] _endpoints;
    private readonly List<TcpListener> _listeners = [];
    private readonly List<Task> _acceptLoops = [];
    private CancellationTokenSource? _stopSource;
    private int _stopped;

    /// <param name="endpoints">监听端点（端口, banner 版本）；省略时用 3838/18 + 3848/63，测试可传端口 0 用临时端口。</param>
    public TcpGameServer(
        GameContext game,
        PacketDispatcher dispatcher,
        ILogger<TcpGameServer>? logger = null,
        IEnumerable<(int Port, int Version)>? endpoints = null)
    {
        _game = game;
        _dispatcher = dispatcher;
        _logger = logger;
        // DI 会为 IEnumerable 参数注入空集而非 null，空集同样回落默认双端口。
        var endpointArray = endpoints?.ToArray();
        _endpoints = endpointArray is { Length: > 0 }
            ? endpointArray
            : [(ServerConstants.EnglishTcpPort, ServerConstants.Version),
                (ServerConstants.ChinaTcpPort, ServerConstants.ChinaVersion)];
    }

    /// <summary>实际绑定的本地端口（启动后有效，临时端口测试用）。</summary>
    public IReadOnlyList<int> BoundPorts =>
        _listeners.Select(l => ((IPEndPoint)l.LocalEndpoint).Port).ToArray();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        foreach (var (port, version) in _endpoints)
        {
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start(backlog: 64);
            _listeners.Add(listener);
            var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            _logger?.LogInformation("Bind to TCP port: {Port} (banner Ver={Version})", boundPort, version);
            _acceptLoops.Add(AcceptLoopAsync(listener, version, _stopSource.Token));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        _stopSource?.Cancel();
        foreach (var listener in _listeners)
        {
            listener.Stop();
        }

        foreach (var session in _game.Sessions)
        {
            session.Close();
        }

        try
        {
            await Task.WhenAll(_acceptLoops).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _logger?.LogWarning("TCP 接受循环未在时限内结束: {Message}", ex.Message);
        }
    }

    public void Dispose()
    {
        _stopSource?.Dispose();
        foreach (var listener in _listeners)
        {
            listener.Dispose();
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, int version, CancellationToken stopToken)
    {
        var localPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        while (!stopToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stopToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            client.NoDelay = true;
            _ = HandleConnectionAsync(client, localPort, version, stopToken);
        }
    }

    private async Task HandleConnectionAsync(
        TcpClient client, int localPort, int version, CancellationToken stopToken)
    {
        var stream = client.GetStream();
        var remote = client.Client.RemoteEndPoint as IPEndPoint;
        ClientSession? session = null;
        session = new ClientSession(
            _game,
            _game.Registry.GetSendOpcode,
            frame =>
            {
                // 写出已由 ClientSession 发送锁串行化；同步写避免帧交错。
                stream.Write(frame, 0, frame.Length);
            },
            () =>
            {
                try
                {
                    client.Close();
                }
                catch (ObjectDisposedException)
                {
                    // 已关闭，幂等。
                }
            },
            localPort,
            remote);

        _game.RegisterSession(session);
        try
        {
            session.SendBanner(version);
            await ReceiveLoopAsync(stream, session, stopToken);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            if (_game.Config.DebugMode)
            {
                _logger?.LogWarning("[ClientSocket] 连接异常 ({Remote}): {Message}", remote, ex.Message);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError("连接处理未预期异常 ({Remote}): {Type}: {Message}",
                remote, ex.GetType().Name, ex.Message);
        }
        finally
        {
            session.MarkDisconnected();
            _game.UnregisterSession(session);
            client.Dispose();
            // 断线清理（离房等）回游戏线程串行执行，与业务状态同一上下文。
            var disconnected = session;
            _game.Executor.Post(() => _game.OnSessionDisconnected?.Invoke(disconnected));
        }
    }

    private async Task ReceiveLoopAsync(NetworkStream stream, ClientSession session, CancellationToken stopToken)
    {
        var receiveSeq = FrameCodec.InitialSeq;
        var buffer = new List<byte>(1024);
        var chunk = new byte[4096];
        while (!stopToken.IsCancellationRequested && session.IsConnected)
        {
            var read = await stream.ReadAsync(chunk, stopToken);
            if (read == 0)
            {
                break;
            }

            buffer.AddRange(chunk.AsSpan(0, read).ToArray());
            if (buffer.Count > MaxReceiveBufferBytes)
            {
                _logger?.LogWarning("接收缓冲超上限 ({Count}B)，断开连接: {Remote}",
                    buffer.Count, session.RemoteEndPoint);
                break;
            }

            while (true)
            {
                var status = FrameCodec.TryDecodeClientFrame(
                    buffer.ToArray(), receiveSeq, out var consumed, out var payload);
                switch (status)
                {
                    case FrameDecodeStatus.NeedMoreData:
                        goto WaitMore;
                    case FrameDecodeStatus.Decoded:
                        buffer.RemoveRange(0, consumed);
                        receiveSeq += FrameCodec.SeqDelta;
                        var captured = payload;
                        _game.Executor.Post(() => _dispatcher.Dispatch(session, captured));
                        break;
                    default:
                        _logger?.LogWarning("帧校验失败 ({Status})，断开连接: {Remote}",
                            status, session.RemoteEndPoint);
                        return;
                }
            }

        WaitMore:
            ;
        }
    }
}
