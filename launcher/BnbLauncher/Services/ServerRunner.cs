using System.Diagnostics;
using System.IO;
using System.Text;

namespace BnbLauncher.Services;

/// <summary>
/// 直接启动 ServerBuild 发布出来的服务端（runtime\build\server\BnbEmu.Server.exe）。
///
/// 编译与运行分离：publish 只在源码变动时发生（见 ServerBuild），平时启动
/// 就是拉起这个 apphost exe。发布是框架依赖的，运行时不在产物目录里，
/// 靠 DOTNET_ROOT 指向编译所用 SDK 自带的 .NET 运行时——目标机器不需要
/// 另外装运行时，内置 SDK 时整条链都在启动器目录内闭环。
/// 工作目录必须是源码根：服务端按相对路径读 Config.yaml、data/、resource/，
/// 存档 bnb.db 也落在源码根。
/// </summary>
public sealed class ServerRunner : IDisposable
{
    private Process? _proc;
    private IntPtr _job;
    private bool _stopping;

    public event Action<string>? Output;
    public event Action<int>? Exited;

    public bool IsRunning => _proc is { HasExited: false };
    public int ProcessId => _proc?.Id ?? 0;
    public string LastCommand { get; private set; } = "";

    public void Start(DotNetInfo dotnet)
    {
        if (IsRunning) throw new InvalidOperationException("The server is already running.");

        if (!File.Exists(AppPaths.ServerExeFile))
            throw new FileNotFoundException(
                "BnbEmu.Server.exe not found (the server has not been published yet)",
                AppPaths.ServerExeFile);
        if (!File.Exists(AppPaths.ServerDllFile))
            throw new InvalidOperationException("The published server assembly is missing; rebuild the server.");

        var psi = new ProcessStartInfo
        {
            FileName = AppPaths.ServerExeFile,
            // 服务端用相对路径读 Config.yaml / data / resource，工作目录必须是源码根
            WorkingDirectory = AppPaths.SourceDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // 框架依赖发布的 apphost 靠 DOTNET_ROOT 找运行时；钉到编译所用的那份 SDK，
        // 内置/系统两种情况都成立，也不会被机器上别的运行时版本带偏。
        psi.Environment["DOTNET_ROOT"] = dotnet.Home;
        psi.Environment["PATH"] = dotnet.Home + ";" + (Environment.GetEnvironmentVariable("PATH") ?? "");
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_NOLOGO"] = "1";

        LastCommand = AppPaths.ServerExeFile + " (DOTNET_ROOT=" + dotnet.Home + ")";

        _stopping = false;
        _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _proc.OutputDataReceived += (_, e) => { if (e.Data is not null) Output?.Invoke(e.Data); };
        _proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) Output?.Invoke(e.Data); };
        _proc.Exited += OnProcessExited;
        _proc.Start();
        _proc.BeginOutputReadLine();
        _proc.BeginErrorReadLine();

        // Job Object 托管：启动器退出/崩溃时服务进程被系统一并回收，不留孤儿
        _job = NativeMethods.CreateKillOnCloseJob();
        if (_job != IntPtr.Zero && !NativeMethods.AssignProcessToJobObject(_job, _proc.Handle))
        {
            NativeMethods.CloseHandle(_job);
            _job = IntPtr.Zero;
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        int code;
        try { code = (sender as Process)?.ExitCode ?? -1; }
        catch { code = -1; }
        if (!_stopping) Exited?.Invoke(code);
    }

    public async Task StopAsync(int timeoutMs = 8000)
    {
        var proc = _proc;
        if (proc is null) return;

        _stopping = true;

        if (_job != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_job);
            _job = IntPtr.Zero;
        }

        try
        {
            if (!proc.HasExited)
            {
                // taskkill 兜底：Job Object 失效时也能带走整个进程树
                await ProcessUtil.RunAsync("taskkill", $"/PID {proc.Id} /T /F",
                    timeout: TimeSpan.FromSeconds(5));
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            if (!proc.HasExited) await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
            // 仅给有限时间刷新异步输出，避免子进程继承管道句柄时无参 WaitForExit() 永久卡死
            await Task.Run(() => proc.WaitForExit(1000));
        }
        catch
        {
            // ignore
        }

        try { proc.Dispose(); } catch { }
        if (ReferenceEquals(_proc, proc)) _proc = null;
        _stopping = false;
    }

    public void Dispose()
    {
        _stopping = true;
        if (_job != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_job);
            _job = IntPtr.Zero;
        }

        var proc = _proc;
        _proc = null;
        if (proc is null) return;

        try
        {
            if (!proc.HasExited) proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignore
        }

        try { proc.Dispose(); } catch { }
    }
}
