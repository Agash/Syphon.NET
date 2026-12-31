namespace Syphon.NET.Tests;

/// <summary>A clock whose one timer fires when the test says so.</summary>
internal sealed class ManualTimer : TimeProvider
{
    private Action? _callback;
    private volatile bool _running;

    public bool IsRunning => _running;

    public void Fire()
    {
        _running = false;
        _callback?.Invoke();
    }

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        _callback = () => callback(state);
        return new Timer(this);
    }

    private sealed class Timer(ManualTimer clock) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            clock._running = dueTime != Timeout.InfiniteTimeSpan;
            return true;
        }

        public void Dispose() => clock._running = false;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
