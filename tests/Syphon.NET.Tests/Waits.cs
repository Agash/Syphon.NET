namespace Syphon.NET.Tests;

/// <summary>Waits with a limit, so a message that never comes fails its test.</summary>
internal static class Waits
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(15);

    extension(Task task)
    {
        public Task Within(CancellationToken cancellationToken) =>
            task.WaitAsync(_limit, TimeProvider.System, cancellationToken);
    }

    extension<T>(Task<T> task)
    {
        public Task<T> Within(CancellationToken cancellationToken) =>
            task.WaitAsync(_limit, TimeProvider.System, cancellationToken);
    }

    /// <summary>
    /// Waits for the effect of a message that crosses the ports on its own time and that nothing reports.
    /// </summary>
    public static async Task UntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (!condition())
        {
            Assert.IsLessThan(
                _limit,
                TimeProvider.System.GetElapsedTime(start),
                "It never happened."
            );
            await Task.Delay(TimeSpan.FromMilliseconds(5), TimeProvider.System, cancellationToken);
        }
    }

    /// <summary>Completes when every message already on its way in this process was handled.</summary>
    public static Task SettledAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Protocol.MessageReceiver.Post(settled.SetResult);
        return settled.Task.Within(cancellationToken);
    }
}
