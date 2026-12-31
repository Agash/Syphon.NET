namespace Syphon.NET.Protocol;

/// <summary>
/// Syphon's distributed notifications for the whole process: observed once, and handed to every subscriber. macOS
/// delivers them through the main thread's run loop whichever thread observes them, so they arrive only while it is
/// served.
/// </summary>
internal static class NotificationHub
{
    private static readonly Lock _gate = new();
    private static readonly List<Action<string, NSDictionary?>> _subscribers = [];
    private static bool _observing;

    /// <summary>Follows the notifications until the result is disposed.</summary>
    /// <param name="subscriber">
    /// Takes a notification's name and the description it carries, on the main thread. It does not throw: that would
    /// unwind into the application's run loop.
    /// </param>
    public static IDisposable Subscribe(Action<string, NSDictionary?> subscriber)
    {
        lock (_gate)
        {
            if (!_observing)
            {
                Observe(SyphonProtocol.Announce);
                Observe(SyphonProtocol.Update);
                Observe(SyphonProtocol.Retire);
                Observe(SyphonProtocol.AnnounceRequest);
                _observing = true;
            }

            _subscribers.Add(subscriber);
        }

        return new Subscription(subscriber);
    }

    public static void Post(string name, string? sender = null, NSDictionary? description = null) =>
        NSDistributedNotificationCenter.DefaultCenter.PostNotificationName(
            name,
            sender,
            description,
            deliverImmediately: true
        );

    private static void Observe(string name)
    {
        using NSString key = new(name);

        // The observer stays for the life of the process, like the hub.
        _ = NSDistributedNotificationCenter.DefaultCenter.AddObserver(key, notification =>
            Deliver(name, notification)
        );
    }

    private static void Deliver(string name, NSNotification notification)
    {
        Action<string, NSDictionary?>[] subscribers;
        lock (_gate)
        {
            subscribers = [.. _subscribers];
        }

        foreach (Action<string, NSDictionary?> subscriber in subscribers)
        {
            subscriber(name, notification.UserInfo);
        }
    }

    private sealed class Subscription(Action<string, NSDictionary?> subscriber) : IDisposable
    {
        public void Dispose()
        {
            lock (_gate)
            {
                _ = _subscribers.Remove(subscriber);
            }
        }
    }
}
