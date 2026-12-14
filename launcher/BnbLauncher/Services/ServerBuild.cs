using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BnbLauncher.Models;

namespace BnbLauncher.Services;

/// <summary>一次构建判定的结果：这次到底编没编、为什么、花了多久。</summary>
public sealed record BuildOutcome(bool Compiled, string Reason, TimeSpan Elapsed);

/// <summary>
/// 服务端编译：只在必要时调用 dotnet publish，成功后在 runtime\build 里留下凭证，
/// 之后启动直接运行发布产物 BnbEmu.Server.exe（见 ServerRunner），不再让 SDK 参与运行时。
///
/// 判定原则是「宁可多编一次，绝不跑旧代码」：任何一项对不上就重编，
/// 而编译失败、被中途杀掉时不会留下凭证，所以下一次启动一定会重来。
///
/// 发布方式是框架依赖的 win-x64 发布（--self-contained false）：产物目录里有
/// apphost exe + 主程序集 + 依赖 dll，运行时由 ServerRunner 用 DOTNET_ROOT
/// 指向所用 SDK 自带的 .NET 运行时，不要求目标机器另外装运行时。
/// 不做自包含/单文件发布：那会把整个运行时塞进产物，每次重编都多写几十 MB，
/// 而启动器本来就已经保证有一份 SDK 在手边。
/// </summary>
public static class ServerBuild
{
    // 首次发布要还原 NuGet 依赖（联网下载），给足时间；增量发布通常几秒到几十秒。
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(15);

    // ── 判定 ────────────────────────────────────────────────────────────

    /// <summary>发布产物是否可以直接用；不能则给出人能看懂的原因。</summary>
    public static bool NeedsBuild(DotNetInfo dotnet, out string reason)
    {
        // 便宜的检查放前面：常见路径（产物齐全）要走完全部检查才能跳过编译，
        // 所以顺序按「一次文件系统调用」到「git 状态扫描」排列。
        if (!File.Exists(AppPaths.ServerExeFile))
        {
            reason = "published server executable is missing";
            return true;
        }

        if (!File.Exists(AppPaths.ServerDllFile))
        {
            reason = "published server assembly is missing";
            return true;
        }

        var stamp = ReadStamp();
        if (stamp is null)
        {
            reason = "no build record";
            return true;
        }

        if (!string.Equals(stamp.ProjectHash, HashProjectFiles(), StringComparison.OrdinalIgnoreCase))
        {
            reason = "project files changed";
            return true;
        }

        if (!string.Equals(stamp.DotNetVersion, dotnet.Version, StringComparison.OrdinalIgnoreCase))
        {
            reason = $".NET SDK changed ({stamp.DotNetVersion} -> {dotnet.Version})";
            return true;
        }

        var outputCount = CountOutputFiles();
        if (outputCount != stamp.OutputFileCount)
        {
            reason = $"published output incomplete ({outputCount}/{stamp.OutputFileCount} files)";
            return true;
        }

        var head = GitSource.TryReadHead();
        if (head is null)
        {
            reason = "git HEAD is unreadable";
            return true;
        }

        if (!string.Equals(stamp.Sha, head.Sha, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"source updated ({Short(stamp.Sha)} -> {head.ShortSha})";
            return true;
        }

        var work = GitSource.ReadWorkTree();
        if (!string.Equals(stamp.WorkTreeHash, work.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            reason = work.Dirty ? "local source modifications" : "working tree changed";
            return true;
        }

        reason = $"sources unchanged ({head.ShortSha}, {(work.Dirty ? "local edits built" : "clean")})";
        return false;
    }

    /// <summary>判定 + 按需编译。force 用于界面上的「重新编译」。</summary>
    public static async Task<BuildOutcome> EnsureAsync(DotNetInfo dotnet, string? proxyUrl, Action<string> log,
        bool force, CancellationToken ct)
    {
        string reason;
        if (force)
        {
            reason = "rebuild requested";
        }
        else
        {
            var check = await Task.Run(() =>
            {
                var needed = NeedsBuild(dotnet, out var r);
                return (needed, r);
            }, ct);
            if (!check.needed) return new BuildOutcome(false, check.r, TimeSpan.Zero);
            reason = check.r;
        }

        return await BuildAsync(dotnet, proxyUrl, reason, log, ct);
    }

    // ── 编译 ────────────────────────────────────────────────────────────

    public static async Task<BuildOutcome> BuildAsync(DotNetInfo dotnet, string? proxyUrl, string reason,
        Action<string> log, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await Task.Run(() => ResetArtifacts(log), ct);

        log($".NET SDK {dotnet.Version} ({(dotnet.IsLocal ? "bundled" : "system")}: {dotnet.Home})");
        if (!string.IsNullOrWhiteSpace(proxyUrl))
            log("NuGet restore will use the configured proxy");

        await RunPublishAsync(dotnet, proxyUrl, log, ct);

        await Task.Run(() =>
        {
            Validate();
            WriteStamp(dotnet);
        }, ct);
        return new BuildOutcome(true, reason, sw.Elapsed);
    }

    /// <summary>
    /// 清空产物：先删凭证再删发布目录，顺序不能反。
    /// 中途崩溃时留在磁盘上的组合必须是「没有凭证 + 不完整产物」（下次必然重编），
    /// 而不是「有凭证 + 半成品」。
    ///
    /// 为什么整个目录删掉而不让 publish 增量覆盖：源文件被删/改名后，
    /// 增量发布不会清掉旧的依赖 dll 与配置文件，残留文件会一直留在产物里；
    /// 发布目录只有几十个文件，全删重写的代价可以忽略，换干净的产物完全值得。
    /// </summary>
    private static void ResetArtifacts(Action<string> log)
    {
        FileOps.TryDeleteFile(AppPaths.BuildStampFile);

        var dir = AppPaths.ServerPublishDir;
        if (!Directory.Exists(dir)) return;

        log($"Clearing {dir}");
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Cannot clear {dir} — stop the running server (or the IDE run) and try again.", ex);
        }
    }

    /// <summary>
    /// 跑一次 dotnet publish（工作目录是源码根，global.json / Directory.Build.props
    /// 都按源码仓库的约定生效）。输出逐行回调给界面，失败时把末尾几行带进异常，
    /// 免得用户只看到一个退出码。
    /// </summary>
    private static async Task RunPublishAsync(DotNetInfo dotnet, string? proxyUrl,
        Action<string> log, CancellationToken ct)
    {
        var env = BuildDotNetEnvironment(dotnet, proxyUrl);
        var lines = new List<string>();

        void OnLine(string line)
        {
            lock (lines)
            {
                lines.Add(line);
                if (lines.Count > 500) lines.RemoveAt(0);
            }

            log(line);
        }

        log("publish: dotnet " + BuildPublishArguments());
        var code = await ProcessUtil.RunStreamingAsync(dotnet.DotNetExe, BuildPublishArguments(),
            AppPaths.SourceDir, env, OnLine, BuildTimeout, ct);

        if (code != 0)
        {
            string tail;
            lock (lines) tail = string.Join(Environment.NewLine, lines.TakeLast(12));
            throw new InvalidOperationException(
                $"dotnet publish failed (exit {code}).{Environment.NewLine}{tail}");
        }
    }

    /// <summary>
    /// publish 的参数串（SelfTest 的探针也用同一套环境，保证自检和真实编译一致）。
    /// 路径一律带引号：启动器目录常带空格，裸拼会在空格处散架。
    /// </summary>
    public static string BuildPublishArguments()
        => "publish " + Quote(AppPaths.ServerProjectFile)
           + " -c Release -r win-x64 --self-contained false"
           + " -o " + Quote(AppPaths.ServerPublishDir)
           + " --nologo -v:m";

    private static string Quote(string path) => "\"" + path + "\"";

    /// <summary>
    /// 编译子进程的环境：PATH 前置 SDK 目录、DOTNET_ROOT 钉到所用 SDK，
    /// 保证编译与运行时用的是同一份 SDK；关掉遥测与首跑体验噪音。
    /// 代理（设置/环境变量/系统代理解析出的那一个）透传给 NuGet 还原，
    /// 否则会出现「git 能拉源码、restore 却超时」的自相矛盾。
    /// </summary>
    public static Dictionary<string, string> BuildDotNetEnvironment(DotNetInfo dotnet, string? proxyUrl)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var env = new Dictionary<string, string>
        {
            ["PATH"] = dotnet.Home + ";" + path,
            ["DOTNET_ROOT"] = dotnet.Home,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
        };

        if (!string.IsNullOrWhiteSpace(proxyUrl))
        {
            env["HTTPS_PROXY"] = proxyUrl;
            env["HTTP_PROXY"] = proxyUrl;
            env["https_proxy"] = proxyUrl;
            env["http_proxy"] = proxyUrl;
        }

        return env;
    }

    /// <summary>编译完的最后一道关：产物真的能拿来启动。</summary>
    private static void Validate()
    {
        if (!File.Exists(AppPaths.ServerExeFile))
            throw new InvalidOperationException(
                "Build finished but BnbEmu.Server.exe is missing — check the dotnet publish output above.");

        if (!File.Exists(AppPaths.ServerDllFile))
            throw new InvalidOperationException(
                "Build finished but BnbEmu.Server.dll is missing — check the dotnet publish output above.");
    }

    // ── 凭证 ────────────────────────────────────────────────────────────

    public static BuildStamp? ReadStamp()
    {
        if (!File.Exists(AppPaths.BuildStampFile)) return null;

        var stamp = JsonStore.Load(AppPaths.BuildStampFile, () => new BuildStamp());
        return string.IsNullOrEmpty(stamp.Sha) ? null : stamp;
    }

    private static void WriteStamp(DotNetInfo dotnet)
    {
        var work = GitSource.ReadWorkTree();
        var stamp = new BuildStamp
        {
            Sha = GitSource.TryReadHead()?.Sha,
            Dirty = work.Dirty,
            WorkTreeHash = work.Fingerprint,
            ProjectHash = HashProjectFiles(),
            DotNetVersion = dotnet.Version,
            OutputFileCount = CountOutputFiles(),
            BuiltAt = DateTime.Now.ToString("O"),
        };

        Directory.CreateDirectory(AppPaths.BuildDir);
        JsonStore.SaveStrict(AppPaths.BuildStampFile, stamp);
    }

    // ── 小工具 ──────────────────────────────────────────────────────────

    private static int CountOutputFiles()
    {
        try
        {
            return Directory.Exists(AppPaths.ServerPublishDir)
                ? Directory.EnumerateFiles(AppPaths.ServerPublishDir, "*", SearchOption.AllDirectories).Count()
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 影响编译结果的项目级文件合并哈希：服务端 csproj（依赖/目标框架）+
    /// 仓库根的 Directory.Build.props / Directory.Packages.props（统一构建设置）+
    /// global.json（SDK 钉版）+ nuget.config（还原源）。文件缺失也记一个标记，
    /// 「从有到无」同样会让哈希变化、触发重编。
    /// </summary>
    private static string HashProjectFiles()
    {
        string[] files =
        [
            AppPaths.ServerProjectFile,
            Path.Combine(AppPaths.SourceDir, "Directory.Build.props"),
            Path.Combine(AppPaths.SourceDir, "Directory.Packages.props"),
            Path.Combine(AppPaths.SourceDir, "global.json"),
            Path.Combine(AppPaths.SourceDir, "nuget.config"),
        ];

        using var sha = SHA256.Create();
        foreach (var file in files)
        {
            var nameBytes = Encoding.UTF8.GetBytes(Path.GetFileName(file) + "\n");
            sha.TransformBlock(nameBytes, 0, nameBytes.Length, null, 0);
            try
            {
                if (File.Exists(file))
                {
                    var content = File.ReadAllBytes(file);
                    sha.TransformBlock(content, 0, content.Length, null, 0);
                }
                else
                {
                    var missing = Encoding.UTF8.GetBytes("<missing>");
                    sha.TransformBlock(missing, 0, missing.Length, null, 0);
                }
            }
            catch
            {
                var unreadable = Encoding.UTF8.GetBytes("<unreadable>");
                sha.TransformBlock(unreadable, 0, unreadable.Length, null, 0);
            }
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!)[..16].ToLowerInvariant();
    }

    private static string Short(string? sha)
        => string.IsNullOrEmpty(sha) ? "?" : sha.Length > 7 ? sha[..7] : sha;
}
