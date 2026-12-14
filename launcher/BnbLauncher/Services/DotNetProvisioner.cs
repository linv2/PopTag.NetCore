using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BnbLauncher.Services;

/// <summary>一份可用的 .NET SDK：根目录（dotnet.exe 所在层）、选中的 SDK 版本、是内置还是系统的。</summary>
public sealed record DotNetInfo(string Home, string Version, bool IsLocal)
{
    /// <summary>dotnet.exe 的完整路径（编译与探测都用它，不靠 PATH 猜）。</summary>
    public string DotNetExe => Path.Combine(Home, "dotnet.exe");

    public string Display => $"{Version} · {(IsLocal ? "Bundled" : "System")}";
}

/// <summary>
/// .NET 10 SDK 的探测与安装，替代原版的 JDK + Maven 两套 provisioner：
/// 服务端是 net10.0 项目，编译（dotnet publish）与运行（框架依赖发布 +
/// DOTNET_ROOT 指向 SDK 自带的运行时）只需要这一份 SDK。
///
/// 探测顺序与原版一致：先内置（runtime\dotnet），再系统已有的
/// （DOTNET_ROOT → PATH → %ProgramFiles%\dotnet），都没有才从微软官方
/// 下载一份到 runtime\dotnet。判定「可用」一律以 `dotnet --list-sdks`
/// 的实际输出为准（有 SDK 且主版本 ≥ 10），不看注册表、不猜目录内容——
/// 只装了运行时、或 PATH 上是个失效垫片的机器，探测会如实返回没有。
/// </summary>
public static partial class DotNetProvisioner
{
    /// <summary>服务端目标框架是 net10.0，SDK 主版本至少要 10。</summary>
    public const int RequiredMajor = 10;

    // 微软官方发布元数据：latest-sdk 给出当前最新 10.x SDK 版本，
    // 对应 release 的 sdk.files 里有 win-x64 zip 的官方下载地址与 SHA-512。
    // 只认 builds.dotnet.microsoft.com 这一个主机，元数据被劫持也换不了下载源。
    private const string ReleasesMetadataUrl =
        "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";
    private const string SdkArchiveName = "dotnet-sdk-win-x64.zip";
    private const string OfficialDownloadHost = "builds.dotnet.microsoft.com";

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?$")]
    private static partial Regex SdkVersionRegex();

    /// <summary>启动器目录内的 SDK（runtime\dotnet）。</summary>
    public static DotNetInfo? GetLocal()
    {
        if (!File.Exists(AppPaths.DotNetExe)) return null;
        if (!Directory.Exists(Path.Combine(AppPaths.DotNetDir, "sdk"))) return null;

        var version = PickBestVersion(ListSdks(AppPaths.DotNetExe));
        return version is null ? null : new DotNetInfo(AppPaths.DotNetDir, version, true);
    }

    /// <summary>
    /// 系统已有的 SDK：依次看 DOTNET_ROOT、PATH 上的 dotnet.exe、
    /// %ProgramFiles%\dotnet。每个候选都实跑 --list-sdks 验证；
    /// 多个候选都可用时优先带 10.x 的（源码根 global.json 把 SDK 钉在
    /// 10.0.x，纯 11 的机器在源码目录里反而选不到 SDK），
    /// 其次取版本最高的。
    /// </summary>
    public static DotNetInfo? GetSystem()
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string? home)
        {
            if (string.IsNullOrWhiteSpace(home)) return;
            var root = home.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (root.Length == 0) return;
            if (seen.Add(root)) candidates.Add(root);
        }

        AddCandidate(Environment.GetEnvironmentVariable("DOTNET_ROOT"));

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            // PATH 里是 dotnet.exe 所在目录，也就是 SDK 根目录本身
            if (File.Exists(Path.Combine(dir.Trim().Trim('"'), "dotnet.exe")))
                AddCandidate(dir);
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFiles.Length > 0) AddCandidate(Path.Combine(programFiles, "dotnet"));

        DotNetInfo? best = null;
        foreach (var home in candidates)
        {
            var exe = Path.Combine(home, "dotnet.exe");
            if (!File.Exists(exe)) continue;

            var version = PickBestVersion(ListSdks(exe));
            if (version is null) continue;

            var info = new DotNetInfo(home, version, false);
            if (best is null || IsPreferred(info, best)) best = info;
        }

        return best;
    }

    /// <summary>两个可用候选谁优先：带 10.x 的压过纯更高主版本的；同类取版本高者。</summary>
    private static bool IsPreferred(DotNetInfo candidate, DotNetInfo current)
    {
        var candidateIs10 = MajorOf(candidate.Version) == RequiredMajor;
        var currentIs10 = MajorOf(current.Version) == RequiredMajor;
        if (candidateIs10 != currentIs10) return candidateIs10;
        return CompareVersions(candidate.Version, current.Version) > 0;
    }

    /// <summary>
    /// 从微软官方下载最新 .NET 10 SDK（win-x64 zip）到 runtime\dotnet。
    /// 流程与原 JDK/Maven 安装一致：解析官方元数据 → 下载（走启动器的
    /// 代理配置）→ SHA-512 校验 → 解压到临时目录 → 校验内容 → 整目录替换。
    /// SDK zip 没有顶层套壳目录（dotnet.exe 就在包根），所以不剥根。
    /// </summary>
    public static async Task<DotNetInfo> InstallAsync(IProgress<SetupProgress>? progress,
        CancellationToken ct = default)
    {
        progress?.Report(SetupProgress.Indeterminate("Resolving .NET SDK download URL"));
        var (version, url, sha512) = await ResolveDownloadAsync(ct);

        var zipPath = Path.Combine(AppPaths.CacheDir, $"dotnet-sdk-{version}-win-x64.zip");

        // 命中缓存只可能是上次装到一半失败了（成功路径会把包删掉）；
        // 哈希对得上才复用，对不上就丢弃重下，绝不拿坏包反复重试。
        if (!File.Exists(zipPath) || !await VerifySha512Async(zipPath, sha512, ct))
        {
            ZipHelper.DiscardArchive(zipPath);
            progress?.Report(new SetupProgress($"Downloading .NET SDK {version}", 0));
            await Downloader.DownloadAsync(url, zipPath,
                Downloader.ForwardProgress(progress, $"Downloading .NET SDK {version}"), ct);

            progress?.Report(SetupProgress.Indeterminate("Verifying .NET SDK package"));
            if (!await VerifySha512Async(zipPath, sha512, ct))
            {
                ZipHelper.DiscardArchive(zipPath);
                throw new InvalidOperationException(
                    "The downloaded .NET SDK package failed SHA-512 verification and was discarded. " +
                    "Check your network (or proxy) and try again.");
            }
        }

        var temp = Path.Combine(AppPaths.CacheDir, "dotnet-extract-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            progress?.Report(SetupProgress.Indeterminate("Extracting .NET SDK"));
            var inner = new Progress<double>(p => progress?.Report(new SetupProgress("Extracting .NET SDK", p)));
            try
            {
                await ZipHelper.ExtractAsync(zipPath, temp, stripSingleRoot: false, inner, ct);
            }
            catch (InvalidDataException)
            {
                // 缓存的压缩包可能已损坏：丢弃后抛错，保证下次重试重新下载而不是永久复用坏包
                ZipHelper.DiscardArchive(zipPath);
                throw;
            }

            if (!File.Exists(Path.Combine(temp, "dotnet.exe"))
                || !Directory.Exists(Path.Combine(temp, "sdk", version)))
                throw new InvalidOperationException(
                    $"Unexpected .NET SDK archive contents: dotnet.exe or sdk\\{version} is missing");

            progress?.Report(SetupProgress.Indeterminate("Installing .NET SDK"));
            await Task.Run(() => FileOps.ReplaceDirectory(temp, AppPaths.DotNetDir), ct);
        }
        finally
        {
            FileOps.TryDeleteDirectory(temp);
        }

        var info = GetLocal() ?? throw new InvalidOperationException(".NET SDK verification failed after installation");

        // 解压且校验通过，安装包（约 200MB）已经没用了，立即丢弃
        ZipHelper.DiscardArchive(zipPath);

        progress?.Report(new SetupProgress($".NET SDK {info.Version} ready", 100));
        return info;
    }

    /// <summary>读官方 releases.json，取出最新 10.x SDK 的 win-x64 zip 地址与 SHA-512。</summary>
    private static async Task<(string Version, string Url, string Sha512)> ResolveDownloadAsync(CancellationToken ct)
    {
        string json;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            json = await Downloader.Http.GetStringAsync(ReleasesMetadataUrl, timeout.Token);
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var latestSdk = root.TryGetProperty("latest-sdk", out var latest) ? latest.GetString() : null;
        if (string.IsNullOrWhiteSpace(latestSdk) || MajorOf(latestSdk) != RequiredMajor)
            throw new InvalidOperationException(
                $"Unexpected .NET release metadata: latest-sdk is '{latestSdk}', expected a 10.x SDK.");

        if (!root.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Unexpected .NET release metadata: no releases list.");

        foreach (var release in releases.EnumerateArray())
        {
            if (!release.TryGetProperty("sdk", out var sdk)) continue;
            var sdkVersion = sdk.TryGetProperty("version", out var v) ? v.GetString() : null;
            if (!string.Equals(sdkVersion, latestSdk, StringComparison.OrdinalIgnoreCase)) continue;
            if (!sdk.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) continue;

            foreach (var file in files.EnumerateArray())
            {
                var name = file.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, SdkArchiveName, StringComparison.OrdinalIgnoreCase)) continue;

                var url = file.TryGetProperty("url", out var u) ? u.GetString() : null;
                var hash = file.TryGetProperty("hash", out var h) ? h.GetString() : null;
                if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(hash) || hash.Trim().Length != 128)
                    throw new InvalidOperationException("Unexpected .NET release metadata: SDK file entry is incomplete.");

                // 只认微软官方下载主机：元数据里混进别的地址一律拒绝
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    || uri.Scheme != Uri.UriSchemeHttps
                    || !string.Equals(uri.Host, OfficialDownloadHost, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Refusing non-official .NET SDK download URL: {url}");

                return (latestSdk, url, hash.Trim());
            }
        }

        throw new InvalidOperationException(
            $"Could not find {SdkArchiveName} for .NET SDK {latestSdk} in the official release metadata.");
    }

    private static async Task<bool> VerifySha512Async(string path, string expectedHex, CancellationToken ct)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var hash = await SHA512.HashDataAsync(stream, ct);
            return Convert.ToHexString(hash).Equals(expectedHex, StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    // ── SDK 探测 ────────────────────────────────────────────────────────

    /// <summary>
    /// 实跑 `dotnet --list-sdks` 并解析版本列表（形如 "10.0.100 [C:\...\sdk]"）。
    /// 探测环境刻意清掉 DOTNET_ROOT：muxer 会优先认它，不清掉的话探 A 目录
    /// 实际报的是 B 目录的 SDK。工作目录放在启动器目录，避免源码根的
    /// global.json 干扰探测结论。
    /// </summary>
    private static IReadOnlyList<string> ListSdks(string dotnetExe)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = dotnetExe,
                Arguments = "--list-sdks",
                WorkingDirectory = AppPaths.BaseDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            psi.Environment.Remove("DOTNET_ROOT");
            psi.Environment.Remove("DOTNET_ROOT(x86)");
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            psi.Environment["DOTNET_NOLOGO"] = "1";
            psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";

            using var proc = Process.Start(psi);
            if (proc is null) return [];

            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(15000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var text = stdout.GetAwaiter().GetResult();
            _ = stderr.GetAwaiter().GetResult();
            if (proc.ExitCode != 0) return [];

            var versions = new List<string>();
            foreach (var line in text.Split('\n'))
            {
                var token = line.Trim().Split(' ', '\t')[0];
                if (SdkVersionRegex().IsMatch(token)) versions.Add(token);
            }

            return versions;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>从版本列表里挑要用的那个：主版本 ≥ 10，优先最高的 10.x，其次最高的主版本。</summary>
    private static string? PickBestVersion(IReadOnlyList<string> versions)
    {
        string? best = null;
        foreach (var version in versions)
        {
            if (MajorOf(version) < RequiredMajor) continue;
            if (best is null) { best = version; continue; }

            var versionIs10 = MajorOf(version) == RequiredMajor;
            var bestIs10 = MajorOf(best) == RequiredMajor;
            if (versionIs10 != bestIs10)
            {
                if (versionIs10) best = version;
            }
            else if (CompareVersions(version, best) > 0)
            {
                best = version;
            }
        }

        return best;
    }

    private static int MajorOf(string version)
    {
        var m = SdkVersionRegex().Match(version.Trim());
        return m.Success && int.TryParse(m.Groups[1].Value, out var major) ? major : 0;
    }

    /// <summary>SDK 版本比较：三段数字优先，正式版压过同号的预发布版。</summary>
    private static int CompareVersions(string a, string b)
    {
        var ma = SdkVersionRegex().Match(a.Trim());
        var mb = SdkVersionRegex().Match(b.Trim());
        if (!ma.Success || !mb.Success) return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

        for (var i = 1; i <= 3; i++)
        {
            var cmp = int.Parse(ma.Groups[i].Value).CompareTo(int.Parse(mb.Groups[i].Value));
            if (cmp != 0) return cmp;
        }

        var preA = ma.Groups[4].Success ? ma.Groups[4].Value : null;
        var preB = mb.Groups[4].Success ? mb.Groups[4].Value : null;
        if (preA is null && preB is null) return 0;
        if (preA is null) return 1;
        if (preB is null) return -1;
        return string.Compare(preA, preB, StringComparison.OrdinalIgnoreCase);
    }
}
