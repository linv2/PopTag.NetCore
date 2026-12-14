using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using BnbEmu.Server.Configuration;

namespace BnbEmu.Server.Data;

// ============================================================================
// 资源文件唯一读取入口
// ============================================================================
// 目标仓库布局（与原版路径语义的对应关系）：
//   原 src/main/resources/*   → 目标根 data/*        （如 data/data/item_def.json、
//                                                     data/localization/zh-CN.tsv、
//                                                     data/opcode_recv.yaml）
//   原 resource/fx/*          → 目标根 resource/fx/* （不变，如 resource/fx/Map/Bula00.bin）
// 本目录各文件里的路径常量已按新布局调整；为兼容仍按原 classpath 相对路径
// （"data/item_def.json"、"localization/zh-CN.tsv"）调用的代码，解析时在
// 「根/<path>」不存在的情况下还会尝试「根/data/<path>」这一旧语义映射。
//
// 定位顺序（契约）：从当前工作目录逐级向上找同时含 data/ 与 resource/ 的目标根，
// 再从程序目录（AppContext.BaseDirectory）逐级向上找；都找不到合格根时，
// 退而逐级把祖先目录本身当根尝试（覆盖只部署了 data/ 或 resource/ 一侧、
// 以及测试临时目录的情形），最后尝试工作目录/程序目录下的裸文件名
// （原版 DataResource 的历史兜底）。
//
// 约定：
//   · 缺失一律抛 InvalidOperationException（fail-fast，异常信息含完整尝试列表）。
//     数据文件是唯一事实源，静默降级只会把问题推迟到某次下发对不上字节时才暴露。
//   · 本类只负责「拿到字节 / 文本 / 目录清单」，不解析内容 —— 解码归各自的 *Info / *Catalog。
//   · 线程安全：无可变状态，每次调用独立解析路径。
// ============================================================================
public static class DataResource
{
    private const string DataDirName = "data";
    private const string ResourceDirName = "resource";

    // 读取资源全部字节。
    // path 为相对目标根的路径，用 / 分隔，如 "data/data/item_def.json"、
    // "resource/fx/Map/Bula00.bin"；允许前导 /（原 classpath 写法），会被归一化掉。
    public static byte[] Bytes(string path) => File.ReadAllBytes(ResolvePath(path));

    // 按文本读取，默认 UTF-8。
    public static string Text(string path, Encoding? encoding = null) =>
        File.ReadAllText(ResolvePath(path), encoding ?? Encoding.UTF8);

    // 打开资源流，调用方负责关闭（Bytes / Text 已代为关闭）。
    // 所有候选路径都不存在时抛 InvalidOperationException，信息含完整尝试列表。
    public static Stream Open(string path) => File.OpenRead(ResolvePath(path));

    // 资源是否存在（不抛异常；路径为空返回 false）。
    public static bool Exists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            ResolvePath(path);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // 解析为实际文件全路径；找不到时抛 InvalidOperationException（含尝试列表）。
    public static string ResolvePath(string path)
    {
        var rel = Normalize(path);
        var tried = new List<string>();
        foreach (var candidate in Candidates(rel))
        {
            tried.Add(candidate);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"找不到资源 {rel}（已按顺序尝试: {string.Join(" , ", tried)}）");
    }

    // 解析为实际目录全路径（供 MapCatalog 枚举 resource/fx/Map 下的 .bin）；
    // 找不到时抛 InvalidOperationException（含尝试列表）。
    public static string ResolveDirectoryPath(string path)
    {
        var rel = Normalize(path);
        var tried = new List<string>();
        foreach (var candidate in Candidates(rel))
        {
            tried.Add(candidate);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"找不到资源目录 {rel}（已按顺序尝试: {string.Join(" , ", tried)}）");
    }

    // 枚举资源目录下指定扩展名的文件名（不含扩展名，序数排序保证遍历确定）。
    // extension 不带点，如 "bin"；扩展名比较大小写敏感，与原版 file.extension == "bin" 一致。
    public static IReadOnlyList<string> ListFileNames(string directoryPath, string extension)
    {
        var dir = ResolveDirectoryPath(directoryPath);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var ext = Path.GetExtension(file);
            if (ext.Length > 1 && string.Equals(ext[1..], extension, StringComparison.Ordinal))
            {
                names.Add(Path.GetFileNameWithoutExtension(file));
            }
        }

        return new List<string>(names);
    }

    private static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var rel = path.TrimStart('/').Replace('\\', '/');
        if (rel.Length == 0)
        {
            throw new ArgumentException("资源路径为空", nameof(path));
        }

        return rel;
    }

    // 候选全路径（去重、保序）：
    //  1. 合格目标根（同时含 data/ 与 resource/）：先 CWD 祖先链，后程序目录祖先链；
    //  2. 祖先目录本身作根（同序）；
    //  3. CWD / 程序目录下的裸文件名。
    // 每个根下先试 <根>/<rel>，再试旧语义映射 <根>/data/<rel>（rel 已是 data/data/... 时跳过重复）。
    private static IEnumerable<string> Candidates(string rel)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var starts = new List<string>();
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            if (!string.IsNullOrEmpty(start) && !starts.Contains(start))
            {
                starts.Add(start);
            }
        }

        foreach (var qualifiedOnly in new[] { true, false })
        {
            foreach (var start in starts)
            {
                for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                {
                    if (qualifiedOnly &&
                        !(Directory.Exists(Path.Combine(dir.FullName, DataDirName)) &&
                          Directory.Exists(Path.Combine(dir.FullName, ResourceDirName))))
                    {
                        continue;
                    }

                    foreach (var candidate in RootCandidates(dir.FullName, rel))
                    {
                        if (seen.Add(candidate))
                        {
                            yield return candidate;
                        }
                    }
                }
            }
        }

        var fileName = rel[(rel.LastIndexOf('/') + 1)..];
        foreach (var start in starts)
        {
            var candidate = Path.GetFullPath(Path.Combine(start, fileName));
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> RootCandidates(string root, string rel)
    {
        yield return Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        // 旧 classpath 语义：原 "data/item_def.json" / "localization/zh-CN.tsv"
        // 在目标布局下位于 data/ 之下。rel 已指向 data/data/... 时不重复尝试。
        if (!rel.StartsWith(DataDirName + "/" + DataDirName + "/", StringComparison.Ordinal))
        {
            yield return Path.GetFullPath(
                Path.Combine(root, DataDirName, rel.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}

// 数据目录的加载日志。骨架的日志系统就绪前先走控制台（与原版 tinylog 输出到控制台一致），
// 文案与原版逐字相同；后续可在此一处切换到 Microsoft.Extensions.Logging。
internal static class DataLog
{
    public static void Info(string message) => Console.WriteLine(message);

    public static void Warn(string message) => Console.Error.WriteLine(message);
}

// 客户端文本编码 ACP = MS936（GBK），统一走 Configuration.ServerConstants.Acp
// （对应原版 utils.ACP = Charset.forName("MS936")）；此处只补严格编码校验，
// 供数据文件解析时复刻 Java CharsetEncoder.canEncode 的 fail-fast 检查。
internal static class ClientTextEncoding
{
    private const int Ms936CodePage = 936;

    static ClientTextEncoding()
    {
        // 先触碰 ServerConstants.Acp 完成 CodePages 注册，再取严格版。
        _ = ServerConstants.Acp;
        AcpStrict = Encoding.GetEncoding(
            Ms936CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static Encoding Acp => ServerConstants.Acp;

    // 严格版：不可编码字符抛 EncoderFallbackException（对应 Java CharsetEncoder.canEncode 校验）。
    public static Encoding AcpStrict { get; }

    public static bool CanEncodeAcp(string value)
    {
        try
        {
            AcpStrict.GetBytes(value);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}

// LE 小端写入辅助（原 codec/SmartStream.kt 的 u8/u16le/u32le/ss 扩展）。
// 块内字段皆为明文，勿用会 XOR 的协议 Encode1/2/4。
internal static class LeWriter
{
    public static void U8(Stream output, int value) => output.WriteByte((byte)(value & 0xFF));

    public static void U16Le(Stream output, int value)
    {
        U8(output, value);
        U8(output, value >> 8);
    }

    public static void U32Le(Stream output, int value)
    {
        U8(output, value);
        U8(output, value >> 8);
        U8(output, value >> 16);
        U8(output, value >> 24);
    }

    // SIM 字符串格式 = [u32 LE 串长][ACP 字节]（客户端 CISmartStream::ReadString sub_78CE60）。
    public static void Ss(Stream output, string value)
    {
        var bytes = ClientTextEncoding.Acp.GetBytes(value);
        U32Le(output, bytes.Length);
        output.Write(bytes, 0, bytes.Length);
    }
}

// JSON 数据文件解析的共用小工具（原版各目录里重复的 stringField/i32/u8 等校验收口于此，
// 错误文案仍由调用方按各自文件名拼装，语义与原版一致：
// 字符串字段必须是 JSON 字符串；整数字段必须是 JSON 数字且落在目标位宽内）。
internal static class JsonData
{
    // 标量文本：字符串取其值，数字/布尔取原文（对应 kaml YamlScalar.content 与
    // kotlinx JsonPrimitive.content）；非标量返回 null。
    public static string? ScalarContent(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => element.GetRawText(),
        _ => null,
    };

    // 整数值：仅 JSON 数字且能装入 int 时有值（对应 kotlinx intOrNull）。
    public static int? IntOrNull(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value)
            ? value
            : null;

    // 长整数值：仅 JSON 数字且能装入 long 时有值（对应 kotlinx longOrNull）。
    public static long? LongOrNull(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value)
            ? value
            : null;
}
