using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace BnbEmu.Server.Networking;

/// <summary>
/// 单线程串行执行器（对应原 Netty 单 worker EventLoop 语义）：
/// 全部业务逻辑（包处理、定时器、房间/对局 tick）在同一逻辑线程串行执行，无锁共享状态。
/// 网络 I/O 线程只负责收发字节并把业务投递到这里。
/// </summary>
public sealed class GameExecutor : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly ILogger<GameExecutor>? _logger;
    private volatile bool _stopped;

    public GameExecutor(ILogger<GameExecutor>? logger = null)
    {
        _logger = logger;
        _thread = new Thread(Run) { Name = "bnbemu-game", IsBackground = true };
        _thread.Start();
    }

    /// <summary>当前是否在游戏逻辑线程上（断言/快路径判断用）。</summary>
    public bool IsOnGameThread => Environment.CurrentManagedThreadId == _thread.ManagedThreadId;

    /// <summary>投递一个业务动作串行执行；已停机时静默丢弃。动作异常只记录，不杀线程。</summary>
    public void Post(Action action)
    {
        if (_stopped)
        {
            return;
        }

        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException)
        {
            // 与 Stop 并发时队列已封口，丢弃即可。
        }
    }

    /// <summary>
    /// 延时调度（对应原 EventLoop schedule）：到期后把动作投递到游戏线程。
    /// 返回的句柄 Dispose 即取消（未到期时生效）。
    /// </summary>
    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var timer = new Timer(_ => Post(action), null, delay, Timeout.InfiniteTimeSpan);
        return timer;
    }

    /// <summary>周期调度：每 interval 在游戏线程执行一次，Dispose 取消。</summary>
    public IDisposable SchedulePeriodic(TimeSpan interval, Action action)
    {
        var timer = new Timer(_ => Post(action), null, interval, interval);
        return timer;
    }

    /// <summary>优雅停机：封口队列、排空已投递动作后结束线程（最多等 timeout）。</summary>
    public void Stop(TimeSpan timeout)
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        _queue.CompleteAdding();
        _thread.Join(timeout);
    }

    public void Dispose()
    {
        Stop(TimeSpan.FromSeconds(5));
        _queue.Dispose();
    }

    private void Run()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // 业务动作异常隔离：记录类型与消息（不记 payload），线程继续。
                _logger?.LogError("游戏逻辑动作异常: {Type}: {Message}", ex.GetType().Name, ex.Message);
            }
        }
    }
}
