using System.IO;

namespace BnbLauncher.Services;

/// <summary>
/// 所有运行期文件都落在启动器 exe 所在目录，绝不写系统目录。
/// 唯一的例外是 NuGet 包缓存：<c>dotnet publish</c> 还原依赖时走系统默认位置
/// （<c>%USERPROFILE%\.nuget\packages</c>），与用户自己跑 dotnet 时一致，
/// 这样能复用已有的包缓存，也不用在 runtime 里再维护一份。
///
/// 目录结构：
///   &lt;启动器目录&gt;\
///     BnbLauncher.exe
///     launcher.config.json     用户设置
///     runtime\
///       state.json             当前安装的提交 / 组件版本
///       dotnet\                .NET 10 SDK（系统没有可用 SDK 时才下载到这里）
///       build\                 服务端发布产物（server\）+ 编译凭证（build-stamp.json）
///       source\                BnbEmu（.NET 版）源码，服务端以此为工作目录运行
///       client\                客户端运行目录（exe/dll 从 resource\other 复制，idd/idx 现打包）
///       update\                启动器自身更新的暂存区（new.exe / pending.json）
///       cache\                 下载缓存（安装成功后安装包即被丢弃，只剩失败重试的残包）
///     logs\
///       launcher-20261111.log
/// </summary>
public static class AppPaths
{
    public static string BaseDir { get; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    public static string RuntimeDir => Path.Combine(BaseDir, "runtime");
    public static string SourceDir => Path.Combine(RuntimeDir, "source");

    /// <summary>启动器自己下载的 .NET SDK 根目录（runtime\dotnet，dotnet.exe 就在这一层）。</summary>
    public static string DotNetDir => Path.Combine(RuntimeDir, "dotnet");

    /// <summary>内置 SDK 的 dotnet.exe；系统 SDK 的路径由 DotNetProvisioner 探测，不在这里记。</summary>
    public static string DotNetExe => Path.Combine(DotNetDir, "dotnet.exe");

    public static string CacheDir => Path.Combine(RuntimeDir, "cache");
    public static string LogsDir => Path.Combine(BaseDir, "logs");

    // ── 服务端构建产物 ──────────────────────────────────────────────────
    // 编译只在源码提交 / 项目文件 / SDK 版本变化时发生（见 ServerBuild），
    // 平时直接运行上次 publish 出来的 BnbEmu.Server.exe，
    // 因此「产物可用」这件事需要一份落盘的凭证（build-stamp.json）。

    /// <summary>runtime\build：发布产物与编译凭证的父目录。</summary>
    public static string BuildDir => Path.Combine(RuntimeDir, "build");

    /// <summary>dotnet publish 的输出目录（框架依赖的 win-x64 发布，含 apphost exe 与依赖 dll）。</summary>
    public static string ServerPublishDir => Path.Combine(BuildDir, "server");

    /// <summary>上次成功编译的记录；只有编译成功才会写，失败/中断一律没有。</summary>
    public static string BuildStampFile => Path.Combine(BuildDir, "build-stamp.json");

    /// <summary>发布出来的服务端可执行文件（apphost），运行时靠 DOTNET_ROOT 找到 .NET 运行时。</summary>
    public static string ServerExeFile => Path.Combine(ServerPublishDir, "BnbEmu.Server.exe");

    /// <summary>服务端主程序集，与 exe 同目录；两者缺一都说明发布产物不完整。</summary>
    public static string ServerDllFile => Path.Combine(ServerPublishDir, "BnbEmu.Server.dll");

    /// <summary>服务端项目文件（源码仓库内的相对位置固定），也是「源码是否落地」的标记。</summary>
    public static string ServerProjectFile =>
        Path.Combine(SourceDir, "src", "BnbEmu.Server", "BnbEmu.Server.csproj");

    /// <summary>客户端运行目录：由 resource 里的 exe/dll 与打包出来的 idd/idx 拼成。</summary>
    public static string ClientDir => Path.Combine(RuntimeDir, "client");

    /// <summary>客户端资源（仓库根下的 resource，可能是 git 子模块，也可能直接随仓库提交）。</summary>
    public static string ResourceDir => Path.Combine(SourceDir, "resource");

    public static string StatePath => Path.Combine(RuntimeDir, "state.json");
    public static string ConfigPath => Path.Combine(BaseDir, "launcher.config.json");

    // ── 启动器自身更新 ──────────────────────────────────────────────────
    // 正在运行的这个 exe 不在这里记：一律用 Environment.ProcessPath 取（见 LauncherUpdater），
    // 免得目录里再放一份可能和真相不一致的「BnbLauncher.exe」路径。

    /// <summary>上一版本，替换时由脚本挪过来；新版本第一次成功启动后仍保留，第二次才清掉。</summary>
    public static string PrevExePath => Path.Combine(BaseDir, "BnbLauncher.exe.prev");

    /// <summary>更新工作目录：暂存的新 exe、pending.json 都在这里，删掉它不会影响别的。</summary>
    public static string UpdateDir => Path.Combine(RuntimeDir, "update");

    /// <summary>
    /// 下载好的新 exe 统一改名成 new.exe 交给替换脚本。脚本里因此不需要写版本号，
    /// 也就永远不会拼错；脚本本身固定是纯 ASCII。
    /// </summary>
    public static string StagedUpdatePath => Path.Combine(UpdateDir, "new.exe");

    public static string PendingUpdatePath => Path.Combine(UpdateDir, "pending.json");

    /// <summary>替换脚本，放在启动器目录（脚本靠 %~dp0 定位，自己不含任何路径字面量）。</summary>
    public static string UpdateScriptPath => Path.Combine(BaseDir, "update-apply.cmd");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(RuntimeDir);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(UpdateDir);
        Directory.CreateDirectory(BuildDir);
    }

    /// <summary>源码是否已落地（用服务端项目文件作为完整性标记）。</summary>
    public static bool SourceExists => File.Exists(ServerProjectFile);
}
