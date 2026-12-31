using System.Diagnostics.CodeAnalysis;
using CoreFoundation;

namespace Syphon.NET;

/// <summary>
/// Serves the main thread's run loop for a console or server host while its work runs. Syphon finds servers through
/// distributed notifications, which macOS delivers only through that run loop: without it a
/// <see cref="SyphonServerDirectory"/> sees no servers, and a <see cref="SyphonServer"/> does not answer the directories
/// of applications started after it. An AppKit or MAUI application serves its run loop already and needs none of this.
/// </summary>
/// <example>
/// <code>
/// return SyphonMainLoop.Run(async () =>
/// {
///     using SyphonServerDirectory directory = new();
///     SyphonServerDescription obs = await directory.WaitForServerAsync(s => s.ApplicationName == "OBS");
///     // ...
///     return 0;
/// });
/// </code>
/// </example>
public static class SyphonMainLoop
{
    /// <summary>Runs the host's work on the thread pool and serves the main run loop until it completes.</summary>
    /// <typeparam name="TResult">What the work returns.</typeparam>
    /// <param name="work">The host's work.</param>
    /// <returns>What the work returned; its exception is thrown here.</returns>
    /// <exception cref="InvalidOperationException">The caller is not the main thread.</exception>
    [SuppressMessage(
        "Usage",
        "VSTHRD002:Avoid problematic synchronous waits",
        Justification = "The task has completed when the run loop returns; reading it hands over its result or its exception."
    )]
    public static TResult Run<TResult>(Func<Task<TResult>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (!NSThread.IsMain)
        {
            throw new InvalidOperationException(
                "The main run loop can only be served from the main thread."
            );
        }

        Task<TResult> running = Task.Run(work);

        // The main queue is served by the run loop, so the stop is never lost: it runs once the loop does.
        _ = running.ContinueWith(
            static _ => DispatchQueue.MainQueue.DispatchAsync(CFRunLoop.Main.Stop),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        while (!running.IsCompleted)
        {
            CFRunLoop.Main.Run();
        }

        return running.GetAwaiter().GetResult();
    }

    /// <summary>Runs the host's work on the thread pool and serves the main run loop until it completes.</summary>
    /// <param name="work">The host's work; its exception is thrown here.</param>
    /// <exception cref="InvalidOperationException">The caller is not the main thread.</exception>
    public static void Run(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _ = Run(async () =>
        {
            await work().ConfigureAwait(false);
            return true;
        });
    }
}
