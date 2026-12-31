using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using CoreFoundation;
using Syphon.NET.Protocol;

namespace Syphon.NET;

/// <summary>
/// The Syphon servers on this computer, kept current from the announcements they make. Those arrive through the main
/// thread's run loop, which an AppKit or MAUI application serves and a console host serves with
/// <see cref="SyphonMainLoop"/>.
/// </summary>
/// <remarks>
/// As in the Syphon framework, whenever any application asks servers to announce themselves, the ones listed that do not
/// answer are dropped.
/// </remarks>
[SuppressMessage(
    "Design",
    "CA1003:Use generic event handler instances",
    Justification = "The events hand over one value, and EventHandler<T> takes any type: a class around it would only be unwrapped again."
)]
public sealed partial class SyphonServerDirectory : IDisposable
{
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly List<Channel<ImmutableArray<SyphonServerDescription>>> _watchers = [];
    private readonly IDisposable _notifications;
    private readonly ITimer _answersDue;
    private ImmutableArray<SyphonServerDescription> _servers = [];

    // The servers that answered the current request; null while none is out.
    private HashSet<string>? _answered;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SyphonServerDirectory"/> class, which listens from now on and asks
    /// every running server to announce itself.
    /// </summary>
    /// <param name="options">What the directory works with.</param>
    public SyphonServerDirectory(SyphonServerDirectoryOptions? options = null)
    {
        options ??= new SyphonServerDirectoryOptions();
        _logger = options.LoggerFactory.CreateLogger<SyphonServerDirectory>();
        _answersDue = options.TimeProvider.CreateTimer(
            _ => OnAnswersDue(),
            state: null,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan
        );
        _notifications = NotificationHub.Subscribe(OnNotification);
        Refresh();
    }

    /// <summary>Raised when a server was found, on the main thread.</summary>
    public event EventHandler<SyphonServerDescription>? ServerAnnounced;

    /// <summary>Raised when a server changed its name, on the main thread.</summary>
    public event EventHandler<SyphonServerDescription>? ServerUpdated;

    /// <summary>Raised when a server stopped, on the main thread.</summary>
    public event EventHandler<SyphonServerDescription>? ServerRetired;

    /// <summary>Gets the servers known now.</summary>
    public ImmutableArray<SyphonServerDescription> Servers
    {
        get
        {
            lock (_gate)
            {
                return _servers;
            }
        }
    }

    /// <summary>Asks every running server to announce itself, which also finds out which listed ones are gone.</summary>
    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NotificationHub.Post(SyphonProtocol.AnnounceRequest);
    }

    /// <summary>Follows the servers: the list as it is, then the new one each time it changes.</summary>
    /// <param name="cancellationToken">Ends the sequence.</param>
    /// <returns>The lists. The sequence ends when the directory is disposed.</returns>
    public IAsyncEnumerable<ImmutableArray<SyphonServerDescription>> WatchAsync(
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return FollowAsync(cancellationToken);
    }

    /// <summary>Waits for a server.</summary>
    /// <param name="match">Which server.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The first server that matches, listed already or announced later.</returns>
    /// <exception cref="ObjectDisposedException">The directory was disposed before a server matched.</exception>
    public async Task<SyphonServerDescription> WaitForServerAsync(
        Func<SyphonServerDescription, bool> match,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(match);
        await foreach (
            ImmutableArray<SyphonServerDescription> servers in WatchAsync(cancellationToken)
                .ConfigureAwait(false)
        )
        {
            if (servers.FirstOrDefault(match) is { } server)
            {
                return server;
            }
        }

        throw new ObjectDisposedException(nameof(SyphonServerDirectory));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (Channel<ImmutableArray<SyphonServerDescription>> watcher in _watchers)
            {
                _ = watcher.Writer.TryComplete();
            }

            _watchers.Clear();
        }

        _notifications.Dispose();
        _answersDue.Dispose();
    }

    private async IAsyncEnumerable<ImmutableArray<SyphonServerDescription>> FollowAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // Whoever reads slowly gets the latest list next.
        var lists = Channel.CreateBounded<ImmutableArray<SyphonServerDescription>>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }
        );
        lock (_gate)
        {
            if (_disposed)
            {
                yield break;
            }

            _watchers.Add(lists);
            _ = lists.Writer.TryWrite(_servers);
        }

        try
        {
            await foreach (
                ImmutableArray<SyphonServerDescription> servers in lists
                    .Reader.ReadAllAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                yield return servers;
            }
        }
        finally
        {
            lock (_gate)
            {
                _ = _watchers.Remove(lists);
            }
        }
    }

    private void OnNotification(string name, NSDictionary? description)
    {
        if (string.Equals(name, SyphonProtocol.AnnounceRequest, StringComparison.Ordinal))
        {
            OnAnnounceRequested();
        }
        else if (
            description is null
            || !ServerDescriptionDictionary.TryRead(
                description,
                out SyphonServerDescription? server
            )
        )
        {
            LogMalformed(name);
        }
        else
        {
            switch (name)
            {
                case SyphonProtocol.Announce:
                    OnAnnounced(server);
                    break;
                case SyphonProtocol.Update:
                    OnUpdated(server);
                    break;
                default:
                    OnRetired(server.Id);
                    break;
            }
        }
    }

    private void OnAnnounced(SyphonServerDescription server)
    {
        lock (_gate)
        {
            _ = _answered?.Add(server.Id);
            if (_disposed || IndexOf(server.Id) >= 0)
            {
                return;
            }

            SetServers(_servers.Add(server));
        }

        LogAnnounced(server.Name, server.ApplicationName, server.Id);
        Raise(ServerAnnounced, server);
    }

    private void OnUpdated(SyphonServerDescription server)
    {
        lock (_gate)
        {
            int index = IndexOf(server.Id);
            if (_disposed || index < 0)
            {
                return;
            }

            SetServers(_servers.SetItem(index, server));
        }

        LogUpdated(server.Name, server.Id);
        Raise(ServerUpdated, server);
    }

    private void OnRetired(string id)
    {
        SyphonServerDescription server;
        lock (_gate)
        {
            int index = IndexOf(id);
            if (_disposed || index < 0)
            {
                return;
            }

            server = _servers[index];
            SetServers(_servers.RemoveAt(index));
        }

        LogRetired(server.Name, server.Id);
        Raise(ServerRetired, server);
    }

    private void OnAnnounceRequested()
    {
        lock (_gate)
        {
            if (_answered is null && !_disposed)
            {
                _answered = [with(StringComparer.Ordinal)];
                _ = _answersDue.Change(SyphonProtocol.AnnounceTimeout, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void OnAnswersDue()
    {
        SyphonServerDescription[] silent;
        lock (_gate)
        {
            if (_answered is not { } answered)
            {
                return;
            }

            _answered = null;
            silent = [.. _servers.Where(server => !answered.Contains(server.Id))];
        }

        foreach (SyphonServerDescription server in silent)
        {
            LogSilent(server.Name, server.Id);

            // On the main thread, like every other change.
            DispatchQueue.MainQueue.DispatchAsync(() => OnRetired(server.Id));
        }
    }

    // Called holding the lock.
    private int IndexOf(string id)
    {
        for (int i = 0; i < _servers.Length; i++)
        {
            if (string.Equals(_servers[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    // Called holding the lock.
    private void SetServers(ImmutableArray<SyphonServerDescription> servers)
    {
        _servers = servers;
        foreach (Channel<ImmutableArray<SyphonServerDescription>> watcher in _watchers)
        {
            _ = watcher.Writer.TryWrite(servers);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "An exception that leaves a native callback ends the process, so what the application's handler raised is logged instead."
    )]
    private void Raise(
        EventHandler<SyphonServerDescription>? handlers,
        SyphonServerDescription server
    )
    {
        try
        {
            handlers?.Invoke(this, server);
        }
        catch (Exception error)
        {
            LogHandlerFailed(error, server.Name);
        }
    }

    [LoggerMessage(
        90,
        LogLevel.Debug,
        "Syphon server \"{Name}\" of {Application} announced ({Id})"
    )]
    private partial void LogAnnounced(string name, string application, string id);

    [LoggerMessage(91, LogLevel.Debug, "Syphon server {Id} is now \"{Name}\"")]
    private partial void LogUpdated(string name, string id);

    [LoggerMessage(92, LogLevel.Debug, "Syphon server \"{Name}\" retired ({Id})")]
    private partial void LogRetired(string name, string id);

    [LoggerMessage(
        93,
        LogLevel.Information,
        "Syphon server \"{Name}\" did not answer an announce request and is dropped ({Id})"
    )]
    private partial void LogSilent(string name, string id);

    [LoggerMessage(
        94,
        LogLevel.Warning,
        "Ignored a Syphon {Notification} notification without a server description"
    )]
    private partial void LogMalformed(string notification);

    [LoggerMessage(95, LogLevel.Error, "A handler for a change of Syphon server \"{Name}\" failed")]
    private partial void LogHandlerFailed(Exception error, string name);
}
