using Microsoft.Extensions.Logging;
using BnbEmu.Server.Networking;

namespace BnbEmu.Server.Protocol;

/// <summary>一条已注册的入站分发（解析实体 + 调用 handler 的闭包）。</summary>
public delegate void PacketDispatch(ClientSession session, ref PacketReader reader);

/// <summary>
/// 显式 opcode 注册表（替代原版 ClassGraph 扫描绑定）：
/// handler 与出站实体类型在启动时显式注册，冲突/未在 yaml 定义立即抛错（fail-fast），
/// 启动校验汇总未注册的 recv/send 名并打日志。
/// 命名映射：入站 XxxRequest 依次尝试 yaml 名 XxxRequest / XxxReq / Xxx（显式传名优先）；
/// 出站 XxxPacket 依次尝试 XxxPacket / Xxx（原 packet 函数名即实体名，变体包显式传原名，
/// 如 SessionInfoResult 与 UserSimpleInfoResult 同为 op4）。
/// </summary>
public sealed class PacketRegistry
{
    private readonly OpcodeTable _table;
    private readonly ILogger<PacketRegistry>? _logger;
    private readonly Dictionary<int, (string Name, PacketDispatch Dispatch)> _handlers = new();
    private readonly Dictionary<Type, (string Name, int Opcode)> _sendByType = new();
    private readonly HashSet<string> _registeredReceiveNames = new();
    private readonly HashSet<string> _registeredSendNames = new();

    public PacketRegistry(OpcodeTable table, ILogger<PacketRegistry>? logger = null)
    {
        _table = table;
        _logger = logger;
    }

    public OpcodeTable Table => _table;
    public int HandlerCount => _handlers.Count;
    public int SendPacketCount => _sendByType.Count;

    /// <summary>注册入站 handler；recvName 为 opcode_recv.yaml 中的原名（省略时按命名映射推导）。</summary>
    public void RegisterHandler<TRequest>(IPacketHandler<TRequest> handler, string? receiveName = null)
        where TRequest : IInboundPacket<TRequest>
    {
        var name = ResolveReceiveName<TRequest>(receiveName);
        var opcode = _table.ReceiveByName[name];
        if (_handlers.TryGetValue(opcode, out var existing))
        {
            throw new InvalidOperationException(
                $"Opcode {opcode} ({name}) 冲突：已绑定 {existing.Name}，被 {typeof(TRequest).Name} 重复定义");
        }

        _handlers[opcode] = (name, (ClientSession session, ref PacketReader reader) =>
        {
            var request = TRequest.Parse(ref reader);
            handler.Handle(session, request);
        });
        _registeredReceiveNames.Add(name);
    }

    /// <summary>注册出站实体类型；sendName 为 opcode_send.yaml 中的原名（省略时按命名映射推导）。</summary>
    public void RegisterSend<TPacket>(string? sendName = null) where TPacket : OutboundPacket
    {
        var name = ResolveSendName<TPacket>(sendName);
        var opcode = _table.SendByName[name];
        if (_sendByType.TryGetValue(typeof(TPacket), out var existing))
        {
            throw new InvalidOperationException(
                $"发包类型 {typeof(TPacket).Name} 重复注册（已绑定 {existing.Name}={existing.Opcode}）");
        }

        _sendByType[typeof(TPacket)] = (name, opcode);
        _registeredSendNames.Add(name);
    }

    public bool TryGetHandler(int opcode, out string? name, out PacketDispatch? dispatch)
    {
        if (_handlers.TryGetValue(opcode, out var entry))
        {
            name = entry.Name;
            dispatch = entry.Dispatch;
            return true;
        }

        name = null;
        dispatch = null;
        return false;
    }

    /// <summary>出站实体 → opcode；未注册抛异常（对照原 Encoder 对未注册 PKT 的 require，不发 -1 opcode）。</summary>
    public int GetSendOpcode(OutboundPacket packet)
    {
        if (_sendByType.TryGetValue(packet.GetType(), out var entry))
        {
            return entry.Opcode;
        }

        throw new InvalidOperationException($"未注册的发送包类型: {packet.GetType().FullName}");
    }

    public bool TryGetSendOpcode(Type packetType, out int opcode)
    {
        if (_sendByType.TryGetValue(packetType, out var entry))
        {
            opcode = entry.Opcode;
            return true;
        }

        opcode = -1;
        return false;
    }

    /// <summary>yaml 中尚无 handler 的 recv 名（启动校验/测试齐全性用）。</summary>
    public IReadOnlyList<string> UnregisteredReceiveNames() =>
        _table.ReceiveByName.Keys.Where(n => !_registeredReceiveNames.Contains(n)).Order().ToArray();

    /// <summary>yaml 中尚无实体类型的 send 名。</summary>
    public IReadOnlyList<string> UnregisteredSendNames() =>
        _table.SendByName.Keys.Where(n => !_registeredSendNames.Contains(n)).Order().ToArray();

    /// <summary>启动校验汇总日志：绑定计数 + 未注册清单（只记名字，不记 payload）。</summary>
    public void LogRegistrationSummary()
    {
        _logger?.LogInformation(
            "opcode 注册完成: 绑定 {Handlers} 个 Handler, 注册 {Send} 个发送包（recv 表 {RecvTotal} 条, send 表 {SendTotal} 条）",
            HandlerCount, SendPacketCount, _table.ReceiveByName.Count, _table.SendByName.Count);
        var missingReceive = UnregisteredReceiveNames();
        if (missingReceive.Count > 0)
        {
            _logger?.LogWarning("尚无 Handler 的 recv opcode（{Count}）: {Names}",
                missingReceive.Count, string.Join(", ", missingReceive));
        }

        var missingSend = UnregisteredSendNames();
        if (missingSend.Count > 0)
        {
            _logger?.LogWarning("尚无实体类型的 send opcode（{Count}）: {Names}",
                missingSend.Count, string.Join(", ", missingSend));
        }
    }

    private string ResolveReceiveName<TRequest>(string? explicitName)
    {
        if (explicitName is not null)
        {
            if (!_table.TryGetReceiveOpcode(explicitName, out _))
            {
                throw new InvalidOperationException(
                    $"Handler {typeof(TRequest).Name} 指定的 recv 名 '{explicitName}' 未在 opcode_recv.yaml 中定义");
            }

            return explicitName;
        }

        var typeName = typeof(TRequest).Name;
        var candidates = new List<string> { typeName };
        if (typeName.EndsWith("Request", StringComparison.Ordinal))
        {
            var stem = typeName[..^"Request".Length];
            candidates.Add(stem + "Req");
            candidates.Add(stem);
        }

        foreach (var candidate in candidates)
        {
            if (_table.TryGetReceiveOpcode(candidate, out _))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Handler {typeName} 未在 opcode_recv.yaml 中定义（尝试过: {string.Join(", ", candidates)}），未绑定");
    }

    private string ResolveSendName<TPacket>(string? explicitName) where TPacket : OutboundPacket
    {
        if (explicitName is not null)
        {
            if (!_table.TryGetSendOpcode(explicitName, out _))
            {
                throw new InvalidOperationException(
                    $"发包 {typeof(TPacket).Name} 指定的 send 名 '{explicitName}' 未在 opcode_send.yaml 中定义");
            }

            return explicitName;
        }

        var typeName = typeof(TPacket).Name;
        var candidates = new List<string> { typeName };
        if (typeName.EndsWith("Packet", StringComparison.Ordinal))
        {
            candidates.Add(typeName[..^"Packet".Length]);
        }

        foreach (var candidate in candidates)
        {
            if (_table.TryGetSendOpcode(candidate, out _))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"发包 {typeName} 未在 opcode_send.yaml 中定义（尝试过: {string.Join(", ", candidates)}），未注册");
    }
}
