using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BnbLauncher.Services;

namespace BnbLauncher.Models;

/// <summary>用户可编辑的设置，存放在启动器目录下。</summary>
public sealed class AppConfig
{
    // 默认拉 .NET 版服务端仓库（原 Kotlin 版是 krrr/BnbEmu，旧配置见 MigrateLegacyDefaults）
    [JsonPropertyName("owner")] public string Owner { get; set; } = "linv2";
    [JsonPropertyName("repo")] public string Repo { get; set; } = "PopTag.NetCore";
    [JsonPropertyName("branch")] public string Branch { get; set; } = "main";

    [JsonPropertyName("autoStartServer")] public bool AutoStartServer { get; set; } = true;
    [JsonPropertyName("autoCheckUpdates")] public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>启动时检查启动器自身有没有新版本（发现了只在顶部提示，不会偷偷替换）。</summary>
    [JsonPropertyName("autoCheckLauncher")] public bool AutoCheckLauncher { get; set; } = true;

    /// <summary>
    /// 可选：HTTPS 代理，形如 http://127.0.0.1:7890。留空则自动检测
    /// （环境变量 HTTPS_PROXY → 系统代理 → git 全局配置 http.proxy）。
    /// libgit2 只支持 http/https 代理，SOCKS 会被忽略并退化为直连。
    /// </summary>
    [JsonPropertyName("proxy")] public string Proxy { get; set; } = "";

    /// <summary>
    /// GitHub 访问通道：direct（默认，直连 github.com）| ghproxy（经 gh-proxy.org 反代）。
    /// 同时作用于源码 clone/更新、子模块、更新清单和启动器 exe 下载；
    /// 和上面的 proxy 不冲突（先换成镜像地址，再按代理规则出网）。
    /// </summary>
    [JsonPropertyName("mirror")] public string Mirror { get; set; } = GitMirror.DirectId;

    /// <summary>给浏览器用的仓库主页：始终直连 github.com，镜像只代理文件下载，不适合看网页。</summary>
    [JsonIgnore] public string RepoUrl => $"https://github.com/{Owner}/{Repo}";

    /// <summary>libgit2 的远端地址：跟着镜像设置走，换通道后 EnsureRemote 会自动改写 origin。</summary>
    [JsonIgnore] public string CloneUrl => GitMirror.Rewrite($"https://github.com/{Owner}/{Repo}.git", Mirror);

    [JsonIgnore] public string DisplayName => $"{Owner}/{Repo}";

    /// <summary>
    /// 旧版（Kotlin 服务端）启动器的默认仓库是 krrr/BnbEmu；.NET 版启动器
    /// 拉那份源码只会得到一个没有 BnbEmu.Server.csproj 的目录、永远起不来。
    /// 配置里正好是旧默认值时直接迁移到新默认仓库；用户改过仓库的配置不动。
    /// 返回 true 表示发生过迁移（调用方负责落盘与打日志）。
    /// </summary>
    public bool MigrateLegacyDefaults()
    {
        if (!string.Equals(Owner, "krrr", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Repo, "BnbEmu", StringComparison.OrdinalIgnoreCase))
            return false;

        Owner = "linv2";
        Repo = "PopTag.NetCore";
        return true;
    }
}

/// <summary>运行时状态（安装版本记录），由启动器维护。</summary>
public sealed class AppState
{
    [JsonPropertyName("installedSha")] public string? InstalledSha { get; set; }
    [JsonPropertyName("installedShortSha")] public string? InstalledShortSha { get; set; }
    [JsonPropertyName("installedMessage")] public string? InstalledMessage { get; set; }
    [JsonPropertyName("installedCommitDate")] public string? InstalledCommitDate { get; set; }
    [JsonPropertyName("installedAt")] public string? InstalledAt { get; set; }
    [JsonPropertyName("dotNetVersion")] public string? DotNetVersion { get; set; }
    [JsonPropertyName("lastCheckUtc")] public string? LastCheckUtc { get; set; }
}

public static class JsonStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = LauncherJsonContext.Default,
    };

    public static T Load<T>(string path, Func<T> fallback) where T : class
    {
        try
        {
            if (!File.Exists(path)) return fallback();
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return fallback();
            return JsonSerializer.Deserialize(json, typeof(T), Options) as T ?? fallback();
        }
        catch
        {
            // 配置损坏时不要阻塞启动，直接回退到默认值
            return fallback();
        }
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            SaveStrict(path, value);
        }
        catch
        {
            // ignore
        }
    }

    public static void SaveStrict<T>(string path, T value)
    {
        var json = JsonSerializer.Serialize(value, typeof(T), Options);
        FileOps.WriteAllTextAtomic(path, json);
    }
}

[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(AppState))]
[JsonSerializable(typeof(BuildStamp))]
[JsonSerializable(typeof(ClientBuildStamp))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(UpdateFeed))]
[JsonSerializable(typeof(PendingUpdate))]
internal partial class LauncherJsonContext : JsonSerializerContext
{
}
