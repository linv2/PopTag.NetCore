using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;

namespace BnbEmu.Server.Protocol;

/// <summary>
/// 入站包分发（对照原 ClientSocket.channelRead0）：
/// 读 Encode2 opcode 查注册表；未知 opcode 忽略并计数、连接保持（原版 return）；
/// handler 异常隔离不崩进程——记录 opcode/包名/长度后断开该连接（原版 exceptionCaught 关连接）。
/// 日志永不记录 payload。
/// </summary>
public sealed class PacketDispatcher
{
    private readonly PacketRegistry _registry;
    private readonly ILogger<PacketDispatcher>? _logger;
    private readonly bool _debugMode;
    private long _unknownCount;
    private long _errorCount;
    private long _handledCount;

    public PacketDispatcher(PacketRegistry registry, bool debugMode = false, ILogger<PacketDispatcher>? logger = null)
    {
        _registry = registry;
        _debugMode = debugMode;
        _logger = logger;
    }

    public long UnknownCount => Interlocked.Read(ref _unknownCount);
    public long ErrorCount => Interlocked.Read(ref _errorCount);
    public long HandledCount => Interlocked.Read(ref _handledCount);

    /// <summary>分发一帧明文 payload（[Encode2(opcode)][字段...]）。应在游戏逻辑线程调用。</summary>
    public void Dispatch(ClientSession session, ReadOnlySpan<byte> payload)
    {
        var reader = new PacketReader(payload);
        int opcode;
        try
        {
            opcode = reader.ReadUInt16();
        }
        catch (ProtocolException)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogWarning("入站包过短无法读 opcode: len={Length}，断开连接", payload.Length);
            session.Close();
            return;
        }

        reader.Opcode = opcode;
        var context = new PacketContext(opcode, _registry.Table.GetReceiveName(opcode), payload.Length);
        if (!_registry.TryGetHandler(opcode, out var name, out var dispatch) || dispatch is null)
        {
            Interlocked.Increment(ref _unknownCount);
            _logger?.LogDebug("[{Name}] {Opcode} | 找不到 Handler | len={Length}",
                context.Name ?? "UNKNOWN", opcode, payload.Length);
            return;
        }

        if (_debugMode)
        {
            _logger?.LogDebug("[{Name}] {Opcode} | 接收 | len={Length}", name, opcode, payload.Length);
        }

        try
        {
            dispatch(session, ref reader);
            Interlocked.Increment(ref _handledCount);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(
                "业务逻辑错误 [{Name}] opcode={Opcode} len={Length} | {Type}: {Message}",
                name, opcode, payload.Length, ex.GetType().Name, ex.Message);
            session.Close();
        }
    }
}
