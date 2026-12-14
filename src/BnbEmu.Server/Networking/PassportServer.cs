using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Networking;

/// <summary>passport 账号视图（与 PlayerService 解耦，Services 模块提供实现）。</summary>
public sealed record PassportAccount(string Username, string CharName, int UserId);

/// <summary>
/// passport 账号来源：0x000B 登录时注册/查询，0x002D 查询角色。
/// Services 模块应以 PlayerService 适配实现并注册到 DI；未注册时 Program 回落内存实现。
/// </summary>
public interface IPassportAccountProvider
{
    PassportAccount LoginOrRegister(string username);
    PassportAccount? FindByUsername(string username);
    PassportAccount ActiveProfile { get; }
}

/// <summary>内存回落账号来源（无持久化时的最小行为：同名同号，角色名=账号名）。</summary>
public sealed class InMemoryPassportAccountProvider : IPassportAccountProvider
{
    private readonly ConcurrentDictionary<string, PassportAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private int _nextUserId = 10000;

    public PassportAccount LoginOrRegister(string username) =>
        _accounts.GetOrAdd(username, name => new PassportAccount(name, name, Interlocked.Increment(ref _nextUserId) - 1));

    public PassportAccount? FindByUsername(string username) =>
        _accounts.TryGetValue(username, out var account) ? account : null;

    public PassportAccount ActiveProfile =>
        _accounts.Values.FirstOrDefault() ?? LoginOrRegister("kcworms1");
}

/// <summary>
/// Nexon Passport 登录服（NMCO nmco_session, TCP 47611），对照原 netty/PassportServer.kt 全部逻辑。
/// 拓扑：每命令独立一条 TCP 连接，客户端发 1 个请求、收 1 个回应后主动 FIN。
/// 外层帧：[frame_len:u16 BE][cmd:u16 BE][container]，total = frame_len + 4。
/// 容器：[0x18][容器长 3B BE = 12B 头 + payload][flags u8（bit0 压缩/bit1 加密）]
/// [uncomp_len 3B BE][key 4B BE][checksum 4B BE 标准 Adler-32][payload]。
/// C→S 加密为 NMCO PCBC（32-bit 明文反馈，S 表 nmconew.dll @0x1017A138）；
/// C→S checksum 与标准算法不符（推测客户端私有算法），服务端一律跳过不校验；
/// S→C 明文下发，checksum 严格等于标准 Adler-32(payload)。
/// 命令：0x000B 登录→0x000C、0x002D 会话查询→0x002E、0x000D 登出→0x000E；
/// 字符串为 [len:u16 LE 字符数][UTF-16LE]。密码永不入日志（原版曾打印，此处修正）。
/// </summary>
public sealed class PassportServer : IHostedService, IDisposable
{
    public const int Port = ServerConstants.PassportTcpPort;
    public const int CommandLogin = 0x000B;
    public const int CommandLoginReply = 0x000C;
    public const int CommandLogout = 0x000D;
    public const int CommandLogoutReply = 0x000E;
    public const int CommandSessionQuery = 0x002D;
    public const int CommandSessionQueryReply = 0x002E;

    /// <summary>16 个 32-bit 静态密钥常数（nmconew.dll @0x1017A138）。</summary>
    private static readonly int[] STable =
    [
        0x40FC1578, 0x113B6C1F, unchecked((int)0x8389CA19), unchecked((int)0xE2196CD8),
        0x74901489, 0x4AAB1566, 0x7B8C12A0, 0x0018FFCD,
        unchecked((int)0xCCAB704B), 0x7B5A8C0F, unchecked((int)0xAA13B891), unchecked((int)0xDE419807),
        0x12FFBCAE, 0x5F5FBA34, 0x10F5AC99, unchecked((int)0xB1C1DD01),
    ];

    private readonly IPassportAccountProvider _accounts;
    private readonly GameExecutor? _executor;
    private readonly bool _debugMode;
    private readonly ILogger<PassportServer>? _logger;
    private readonly int _port;
    private readonly ConcurrentDictionary<string, PassportSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private TcpListener? _listener;
    private CancellationTokenSource? _stopSource;
    private Task? _acceptLoop;

    /// <summary>一次成功的 passport 登录会话（0x000B 登记 / 0x000D 登出时移除）。</summary>
    public sealed record PassportSession(string PassportId, PassportAccount Account, long LoginTimeMillis);

    public sealed record LoginRequest(string Username, string Password)
    {
        /// <summary>密码脱敏，永不打印本体。</summary>
        public override string ToString() => $"LoginRequest {{ Username = {Username}, Password = *** }}";
    }

    /// <param name="executor">业务串行执行器：账号注册/查询投递到游戏线程（原版同在单 EventLoop）；省略时直接执行（测试）。</param>
    /// <param name="port">监听端口，测试可传 0 用临时端口。</param>
    public PassportServer(
        IPassportAccountProvider accounts,
        GameExecutor? executor = null,
        bool debugMode = false,
        ILogger<PassportServer>? logger = null,
        int port = Port)
    {
        _accounts = accounts;
        _executor = executor;
        _debugMode = debugMode;
        _logger = logger;
        _port = port;
    }

    /// <summary>实际绑定端口（启动后有效）。</summary>
    public int BoundPort => _listener is null ? _port : ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int OnlineCount => _sessions.Count;

    /// <summary>0x000B 登录成功后登记会话（同一账号重复登录直接覆盖旧会话）。</summary>
    public PassportSession OpenSession(PassportAccount account)
    {
        var passportId = "NGP" + account.Username;
        var session = new PassportSession(
            passportId, account, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _sessions[passportId] = session;
        return session;
    }

    /// <summary>0x000D 登出：移除并返回会话；未知/重复登出回 null（客户端仍收到成功码）。</summary>
    public PassportSession? CloseSession(string passportId) =>
        string.IsNullOrWhiteSpace(passportId)
            ? null
            : _sessions.TryRemove(passportId, out var session) ? session : null;

    public bool IsOnline(string passportId) => _sessions.ContainsKey(passportId);

    /// <summary>NMCO PCBC 解密（32-bit 明文反馈，尾部不足 4B 原样保留）。</summary>
    public static byte[] DecryptPcbc(ReadOnlySpan<byte> cipher, int key)
    {
        var plain = cipher.ToArray();
        var prev = 0;
        for (var i = 0; i < plain.Length / 4; i++)
        {
            var offset = i * 4;
            var c = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(offset));
            var p = c ^ (key ^ STable[i & 0x0F] ^ prev);
            BinaryPrimitives.WriteInt32LittleEndian(plain.AsSpan(offset), p);
            prev = p;
        }

        return plain;
    }

    /// <summary>NMCO PCBC 加密（32-bit 明文反馈）。</summary>
    public static byte[] EncryptPcbc(ReadOnlySpan<byte> plain, int key)
    {
        var cipher = plain.ToArray();
        var prev = 0;
        for (var i = 0; i < cipher.Length / 4; i++)
        {
            var offset = i * 4;
            var p = BinaryPrimitives.ReadInt32LittleEndian(cipher.AsSpan(offset));
            var c = p ^ (key ^ STable[i & 0x0F] ^ prev);
            BinaryPrimitives.WriteInt32LittleEndian(cipher.AsSpan(offset), c);
            prev = p;
        }

        return cipher;
    }

    /// <summary>构造 0x18 流容器（含标准 Adler-32 校验值）。</summary>
    public static byte[] BuildContainer(ReadOnlySpan<byte> payload, int flags = 0, int key = 0)
    {
        var checksum = Adler32.ComputeStandard(payload);
        var bodyLength = 12 + payload.Length;
        var container = new byte[4 + bodyLength];
        container[0] = 0x18;
        WriteMediumBigEndian(container.AsSpan(1), bodyLength);
        container[4] = (byte)flags;
        WriteMediumBigEndian(container.AsSpan(5), payload.Length);
        BinaryPrimitives.WriteInt32BigEndian(container.AsSpan(8), key);
        BinaryPrimitives.WriteInt32BigEndian(container.AsSpan(12), checksum);
        payload.CopyTo(container.AsSpan(16));
        return container;
    }

    /// <summary>构造外层帧：[frame_len:u16 BE][cmd:u16 BE][container]。</summary>
    public static byte[] BuildFrame(int command, ReadOnlySpan<byte> payload)
    {
        var container = BuildContainer(payload);
        var frame = new byte[4 + container.Length];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)container.Length);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), (ushort)command);
        container.CopyTo(frame.AsSpan(4));
        return frame;
    }

    /// <summary>编码 UTF-16LE 字符串：[len:u16 LE 字符长][UTF-16LE 字节流]。</summary>
    public static byte[] EncodeString(string value)
    {
        var chars = Encoding.Unicode.GetBytes(value);
        var bytes = new byte[2 + chars.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value.Length);
        chars.CopyTo(bytes.AsSpan(2));
        return bytes;
    }

    /// <summary>从 LE 缓冲解码一个 UTF-16LE 字符串并推进偏移；不足时回空串。</summary>
    public static string DecodeString(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (buffer.Length - offset < 2)
        {
            return "";
        }

        var charLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer[offset..]);
        offset += 2;
        var byteLength = charLength * 2;
        if (buffer.Length - offset < byteLength)
        {
            return "";
        }

        var value = Encoding.Unicode.GetString(buffer.Slice(offset, byteLength));
        offset += byteLength;
        return value;
    }

    /// <summary>
    /// 构造 S→C 0x000C 登录回应：[returnCode u32 LE（0 成功，20015 密码错误）]
    /// [sessionType 串][passportId 串][0][0][0]。
    /// </summary>
    public static byte[] BuildReply0C(int returnCode, string sessionType, string passportId)
    {
        var s1 = EncodeString(sessionType);
        var s2 = EncodeString(passportId);
        var payload = new byte[4 + s1.Length + s2.Length + 12];
        BinaryPrimitives.WriteInt32LittleEndian(payload, returnCode);
        s1.CopyTo(payload.AsSpan(4));
        s2.CopyTo(payload.AsSpan(4 + s1.Length));
        return BuildFrame(CommandLoginReply, payload);
    }

    /// <summary>
    /// 构造 S→C 0x002E 会话查询回应：[returnCode u32 LE][32B 前缀（[15]=1）][userId u32 LE][charName 串]。
    /// 抓包尾部 65B 固定块客户端反序列化器不消费，生产端不下发（见 PassportTest 历史尾块）。
    /// </summary>
    public static byte[] BuildReply2E(int returnCode, int userId, string charName)
    {
        var nameBytes = EncodeString(charName);
        var payload = new byte[4 + 32 + 4 + nameBytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, returnCode);
        payload[4 + 15] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4 + 32), userId);
        nameBytes.CopyTo(payload.AsSpan(4 + 32 + 4));
        return BuildFrame(CommandSessionQueryReply, payload);
    }

    /// <summary>构造 S→C 0x000E 登出回应：明文容器 + u32 LE returnCode（0 成功）。</summary>
    public static byte[] BuildReply0E(int returnCode = 0)
    {
        Span<byte> payload = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(payload, returnCode);
        return BuildFrame(CommandLogoutReply, payload);
    }

    /// <summary>解析 C→S 0x000B 登录请求容器（用户名+密码，后续 domain/常量字段忽略）。</summary>
    public static LoginRequest? ParseLoginRequest(ReadOnlySpan<byte> container)
    {
        var plain = DecryptContainerPayload(container);
        if (plain is null)
        {
            return null;
        }

        var offset = 0;
        var username = DecodeString(plain, ref offset);
        var password = DecodeString(plain, ref offset);
        return new LoginRequest(username, password);
    }

    /// <summary>解析 C→S 0x002D 会话查询容器 → "NGP"+username。</summary>
    public static string? ParseSessionQueryRequest(ReadOnlySpan<byte> container) =>
        ParseSingleStringRequest(container);

    /// <summary>解析 C→S 0x000D 登出容器 → passportId（"NGP"+username）。</summary>
    public static string? ParseLogoutRequest(ReadOnlySpan<byte> container) =>
        ParseSingleStringRequest(container);

    private static string? ParseSingleStringRequest(ReadOnlySpan<byte> container)
    {
        var plain = DecryptContainerPayload(container);
        if (plain is null)
        {
            return null;
        }

        var offset = 0;
        return DecodeString(plain, ref offset);
    }

    /// <summary>
    /// 读容器头并按 flags bit1 决定是否 PCBC 解密，返回明文 payload；
    /// 容器过短/魔数错误返回 null。C→S checksum 不校验（见类注释）。
    /// </summary>
    private static byte[]? DecryptContainerPayload(ReadOnlySpan<byte> container)
    {
        if (container.Length < 20 || container[0] != 0x18)
        {
            return null;
        }

        var flags = container[4];
        var key = BinaryPrimitives.ReadInt32BigEndian(container[8..]);
        var cipher = container[16..];
        return (flags & 0x02) != 0 ? DecryptPcbc(cipher, key) : cipher.ToArray();
    }

    private static void WriteMediumBigEndian(Span<byte> destination, int value)
    {
        destination[0] = (byte)(value >> 16);
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)value;
    }

    /// <summary>
    /// 处理一帧请求并返回回应帧（未知命令返回 null 忽略）。业务账号操作经执行器串行化；
    /// 本方法同步等待执行结果（passport 为短连接请求-回应，阻塞 I/O 线程可接受，与原单 EventLoop 等价语义）。
    /// </summary>
    public byte[]? HandleFrame(int command, ReadOnlySpan<byte> container, EndPoint? remote = null)
    {
        if (_debugMode)
        {
            _logger?.LogDebug("[Passport] 0x{Command:X4} | 接收 | {Remote} | len={Length}",
                command, remote, container.Length);
        }

        var containerCopy = container.ToArray();
        return RunOnGameThread(() => HandleFrameCore(command, containerCopy));
    }

    private byte[]? HandleFrameCore(int command, byte[] container)
    {
        switch (command)
        {
            case CommandLogin:
            {
                var request = ParseLoginRequest(container);
                var username = !string.IsNullOrWhiteSpace(request?.Username) ? request.Username : "kcworms1";
                _logger?.LogInformation("[Passport] 登录验证: 账号={Username}", username);
                var profile = _accounts.LoginOrRegister(username);
                OpenSession(profile);
                return BuildReply0C(0, "nmco_session", "NGP" + username);
            }
            case CommandSessionQuery:
            {
                var target = ParseSessionQueryRequest(container) ?? "";
                var username = target.StartsWith("NGP", StringComparison.Ordinal) ? target[3..] : target;
                _logger?.LogInformation("[Passport] 会话查询: 目标={Target} (账号={Username})", target, username);
                var profile = _accounts.FindByUsername(username) ?? _accounts.ActiveProfile;
                _logger?.LogInformation("[Passport] 会话返回: 角色名={CharName}, 账号数值={UserId}",
                    profile.CharName, profile.UserId);
                return BuildReply2E(0, profile.UserId, profile.CharName);
            }
            case CommandLogout:
            {
                var target = ParseLogoutRequest(container) ?? "";
                var closed = CloseSession(target);
                if (closed is not null)
                {
                    _logger?.LogInformation(
                        "[Passport] 用户登出: 账号={Username}, 角色={CharName}, 剩余在线={Online}",
                        closed.Account.Username, closed.Account.CharName, _sessions.Count);
                }
                else
                {
                    _logger?.LogInformation(
                        "[Passport] 用户登出: 目标={Target}（无对应在线会话，仍回成功; 目前在线={Online}）",
                        target, _sessions.Count);
                }

                return BuildReply0E(0);
            }
            default:
                if (_debugMode)
                {
                    _logger?.LogDebug("[Passport] 0x{Command:X4} 未知命令, 忽略", command);
                }

                return null;
        }
    }

    private T RunOnGameThread<T>(Func<T> action)
    {
        if (_executor is null || _executor.IsOnGameThread)
        {
            return action();
        }

        using var done = new ManualResetEventSlim();
        T result = default!;
        Exception? failure = null;
        _executor.Post(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
        if (failure is not null)
        {
            throw failure;
        }

        return result;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start(backlog: 64);
        _logger?.LogInformation("Bind to TCP port: {Port} (passport)", BoundPort);
        _acceptLoop = AcceptLoopAsync(_stopSource.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopSource?.Cancel();
        _listener?.Stop();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                _logger?.LogWarning("passport 接受循环未在时限内结束: {Message}", ex.Message);
            }
        }
    }

    public void Dispose()
    {
        _stopSource?.Dispose();
        _listener?.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken stopToken)
    {
        while (!stopToken.IsCancellationRequested && _listener is not null)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(stopToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            client.NoDelay = true;
            _ = HandleConnectionAsync(client, stopToken);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken stopToken)
    {
        using (client)
        {
            var stream = client.GetStream();
            var buffer = new List<byte>(512);
            var chunk = new byte[4096];
            try
            {
                while (!stopToken.IsCancellationRequested)
                {
                    var read = await stream.ReadAsync(chunk, stopToken);
                    if (read == 0)
                    {
                        break;
                    }

                    buffer.AddRange(chunk.AsSpan(0, read).ToArray());
                    // 帧：[len:u16 BE][cmd:u16 BE][payload: len bytes]，可粘包逐帧处理。
                    while (buffer.Count >= 2)
                    {
                        var length = (buffer[0] << 8) | buffer[1];
                        if (buffer.Count < 4 + length)
                        {
                            break;
                        }

                        var command = (buffer[2] << 8) | buffer[3];
                        var container = buffer.Skip(4).Take(length).ToArray();
                        buffer.RemoveRange(0, 4 + length);
                        var reply = HandleFrame(command, container, client.Client.RemoteEndPoint);
                        if (reply is not null)
                        {
                            await stream.WriteAsync(reply, stopToken);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException
                                           or OperationCanceledException)
            {
                if (_debugMode)
                {
                    _logger?.LogWarning("[Passport] {Message}", ex.Message);
                }
            }
        }
    }
}
