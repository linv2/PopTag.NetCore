using Microsoft.Extensions.Logging;
using YamlDotNet.RepresentationModel;

namespace BnbEmu.Server.Protocol;

/// <summary>
/// opcode 映射表（数据源 data/opcode_recv.yaml / data/opcode_send.yaml，原样保留）。
/// 原版靠 ClassGraph 扫描 handler 名/packet 类名绑定；.NET 版由 <see cref="PacketRegistry"/> 显式注册，
/// 本类只负责加载与查询。重复 opcode（不同名同号，如 send op4 两变体）合法保留；
/// 同名重复定义以最后一条为准并告警。
/// </summary>
public sealed class OpcodeTable
{
    /// <summary>原版 handlerArray 容量，recv opcode 须在此范围内。</summary>
    public const int HandlerCapacity = 1000;

    private readonly Dictionary<string, int> _receiveByName;
    private readonly Dictionary<string, int> _sendByName;
    private readonly Dictionary<int, string> _receiveNameByOpcode;

    private OpcodeTable(
        Dictionary<string, int> receiveByName,
        Dictionary<string, int> sendByName,
        Dictionary<int, string> receiveNameByOpcode)
    {
        _receiveByName = receiveByName;
        _sendByName = sendByName;
        _receiveNameByOpcode = receiveNameByOpcode;
    }

    public IReadOnlyDictionary<string, int> ReceiveByName => _receiveByName;
    public IReadOnlyDictionary<string, int> SendByName => _sendByName;

    /// <summary>按 opcode 查收包名，越界/未知返回 null（对照原 OpcodeManager.getRecvOpName）。</summary>
    public string? GetReceiveName(int opcode) =>
        opcode is >= 0 and < HandlerCapacity && _receiveNameByOpcode.TryGetValue(opcode, out var name)
            ? name
            : null;

    public bool TryGetReceiveOpcode(string name, out int opcode) => _receiveByName.TryGetValue(name, out opcode);

    public bool TryGetSendOpcode(string name, out int opcode) => _sendByName.TryGetValue(name, out opcode);

    /// <summary>从 data 目录加载两张表；目录缺失 fail-fast（与 DataResource 约定一致）。</summary>
    public static OpcodeTable LoadFromDataDirectory(string? dataDirectory = null, ILogger? logger = null)
    {
        var directory = dataDirectory ?? LocateDataDirectory()
            ?? throw new DirectoryNotFoundException(
                "找不到 data/opcode_recv.yaml：请在仓库根目录启动，或设置环境变量 BNBEMU_DATA_DIR");
        var receive = ParseYamlFile(Path.Combine(directory, "opcode_recv.yaml"), logger);
        var send = ParseYamlFile(Path.Combine(directory, "opcode_send.yaml"), logger);

        var receiveNameByOpcode = new Dictionary<int, string>();
        foreach (var (name, opcode) in receive)
        {
            if (opcode is < 0 or >= HandlerCapacity)
            {
                logger?.LogWarning(
                    "opcode_recv.yaml 中 {Name}={Opcode} 超出 handler 范围 (0..{Max})，将被忽略",
                    name, opcode, HandlerCapacity - 1);
                continue;
            }

            if (receiveNameByOpcode.TryGetValue(opcode, out var previous) && previous != name)
            {
                logger?.LogWarning("opcode_recv.yaml 存在重复收包 opcode {Opcode}: {Previous} 被 {Name} 覆盖",
                    opcode, previous, name);
            }

            receiveNameByOpcode[opcode] = name;
        }

        logger?.LogInformation("opcode 表加载完成: recv {Recv} 条, send {Send} 条", receive.Count, send.Count);
        return new OpcodeTable(receive, send, receiveNameByOpcode);
    }

    /// <summary>由内存字典构造（测试用）。</summary>
    public static OpcodeTable FromMaps(
        IReadOnlyDictionary<string, int> receive, IReadOnlyDictionary<string, int> send)
    {
        var receiveNameByOpcode = new Dictionary<int, string>();
        foreach (var (name, opcode) in receive)
        {
            if (opcode is >= 0 and < HandlerCapacity)
            {
                receiveNameByOpcode[opcode] = name;
            }
        }

        return new OpcodeTable(
            new Dictionary<string, int>(receive), new Dictionary<string, int>(send), receiveNameByOpcode);
    }

    /// <summary>
    /// 定位 data 目录：环境变量 BNBEMU_DATA_DIR 优先，其次从 CWD 与程序目录逐级向上找 data/opcode_recv.yaml。
    /// （Data 模块的 DataResource 落地后可统一走它，本方法保留为协议层自包含定位。）
    /// </summary>
    public static string? LocateDataDirectory()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("BNBEMU_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(fromEnvironment)
            && File.Exists(Path.Combine(fromEnvironment, "opcode_recv.yaml")))
        {
            return fromEnvironment;
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, "data");
                if (File.Exists(Path.Combine(candidate, "opcode_recv.yaml")))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }
        }

        return null;
    }

    private static Dictionary<string, int> ParseYamlFile(string path, ILogger? logger)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"找不到 opcode 表: {path}", path);
        }

        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(path)));
        var result = new Dictionary<string, int>();
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            return result;
        }

        foreach (var (keyNode, valueNode) in root.Children)
        {
            if (keyNode is not YamlScalarNode { Value: { } name }
                || valueNode is not YamlScalarNode { Value: { } raw }
                || !int.TryParse(raw.Trim(), out var opcode))
            {
                logger?.LogWarning("{Path} 中存在无法解析的条目，已跳过", path);
                continue;
            }

            if (result.TryGetValue(name, out var previous) && previous != opcode)
            {
                logger?.LogWarning("{Path} 中 {Name} 重复定义: {Previous} 被 {Opcode} 覆盖", path, name, previous, opcode);
            }

            result[name] = opcode;
        }

        return result;
    }
}
