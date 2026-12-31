using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Syphon.NET.Graphics;
using Syphon.NET.Protocol;

namespace Syphon.NET;

/// <summary>
/// Receives the frames a Syphon server publishes. A frame is the server's own surface, so receiving one costs no copy.
/// The server renders its next frame into the same surface; <see cref="SyphonFrame.CopyAsync"/> keeps one.
/// </summary>
public sealed partial class SyphonClient : IDisposable
{
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly FrameCopier _copier;

    // Something happened since the receiving loop last looked: frames that arrive meanwhile are one signal.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite }
    );

    private SharedSurface? _openSurface;
    private long _lastFrame;
    private int _running;
    private volatile bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="SyphonClient"/> class and connects it to a server.</summary>
    /// <param name="server">
    /// The server, from a <see cref="SyphonServerDirectory"/> or another process's
    /// <see cref="SyphonServerDescription.ToPropertyList"/>.
    /// </param>
    /// <param name="options">How the client receives.</param>
    /// <exception cref="ArgumentException">The server does not share IOSurfaces.</exception>
    /// <exception cref="SyphonException">The client's message port could not be opened.</exception>
    public SyphonClient(SyphonServerDescription server, SyphonClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!server.SharesIOSurfaces)
        {
            throw new ArgumentException("The server shares no IOSurfaces.", nameof(server));
        }

        options ??= new SyphonClientOptions();
        _logger = options.LoggerFactory.CreateLogger<SyphonClient>();
        _time = options.TimeProvider;
        _copier = new FrameCopier(options.Device);
        Server = server;
        ServerName = server.Name;
        Connection = new ClientConnection(server.Id, new Events(this));
        if (Connection.IsServerRunning)
        {
            LogConnected(server.Name, server.ApplicationName, server.Id);
        }
        else
        {
            LogUnreachable(server.Name, server.Id);
        }
    }

    /// <summary>Raised when the server stops, on a thread of the library's or on the main thread.</summary>
    public event EventHandler? ServerRetired;

    /// <summary>Gets the server, as it described itself when the client was made.</summary>
    public SyphonServerDescription Server { get; }

    /// <summary>Gets the server's current name, which it may change while it runs.</summary>
    public string ServerName
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        private set
        {
            lock (_gate)
            {
                field = value;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the server is running. A client belongs to the server it was made for; one that starts again is another
    /// server.
    /// </summary>
    public bool IsServerRunning => Connection.IsServerRunning;

    /// <summary>Gets a value indicating whether the server has published a frame this client has not taken.</summary>
    public bool HasNewFrame
    {
        get
        {
            lock (_gate)
            {
                return Connection.FrameNumber > _lastFrame;
            }
        }
    }

    internal ClientConnection Connection { get; }

    /// <summary>Takes the server's current frame, new or not (<see cref="SyphonFrame.IsNew"/>).</summary>
    /// <param name="frame">The frame; dispose it before taking the next one.</param>
    /// <returns>
    /// Whether there is a frame: the server has published one and is running (<see cref="IsServerRunning"/>).
    /// </returns>
    /// <exception cref="InvalidOperationException">The previous frame is still held.</exception>
    public bool TryReceive(out SyphonFrame frame)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_openSurface is not null)
            {
                throw new InvalidOperationException("A frame is still held; dispose it first.");
            }

            if (!Connection.TryHoldFrame(out SharedSurface? surface, out long number))
            {
                frame = default;
                return false;
            }

            bool isNew = number > _lastFrame;
            _lastFrame = number;
            _openSurface = surface;
            surface.Surface.IncrementUseCount();
            frame = new SyphonFrame(this, surface.Surface, number, isNew, _time.GetElapsedTime(0));
            return true;
        }
    }

    /// <summary>
    /// Hands the server's frames to a handler as it publishes them, until the server stops. Frames published while the
    /// handler runs are one afterwards, the latest.
    /// </summary>
    /// <param name="handler">Called with each new frame on the thread pool; the frame is valid until it returns.</param>
    /// <param name="cancellationToken">Stops receiving.</param>
    /// <returns>Completes when the server stops or the client is disposed, and fails with the handler's exception.</returns>
    /// <exception cref="InvalidOperationException">The client is receiving already.</exception>
    public async Task RunAsync(
        SyphonFrameHandler handler,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("The client is receiving already.");
        }

        try
        {
            // The handler never runs on the caller's thread.
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            while (!_disposed && IsServerRunning)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Deliver(handler);
                if (!await _signal.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                _ = _signal.Reader.TryRead(out _);
            }
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Leaves the server. A frame that is still held stays valid until it is disposed.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _ = _signal.Writer.TryComplete();
        Connection.Dispose();
        _copier.Dispose();
    }

    internal void EndFrame(long number)
    {
        SharedSurface surface;
        lock (_gate)
        {
            if (_openSurface is null || number != _lastFrame)
            {
                return;
            }

            surface = _openSurface;
            _openSurface = null;
        }

        surface.Surface.DecrementUseCount();
        surface.Release();
    }

    internal Task<SyphonFrameCopy> CopyAsync(in SyphonFrame frame)
    {
        SharedSurface surface;
        lock (_gate)
        {
            if (_openSurface is null || frame.Number != _lastFrame)
            {
                throw new InvalidOperationException("The frame was disposed.");
            }

            surface = _openSurface.Hold();
        }

        return CopyAsync(surface, frame.Number, frame.ObservedAt);
    }

    private async Task<SyphonFrameCopy> CopyAsync(
        SharedSurface surface,
        long number,
        TimeSpan observedAt
    )
    {
        try
        {
            IOSurface.IOSurface copy = await _copier.CopyAsync(surface).ConfigureAwait(false);
            return new SyphonFrameCopy(_copier, copy, number, observedAt);
        }
        finally
        {
            surface.Release();
        }
    }

    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "There is nothing to dispose of a frame that was not received."
    )]
    private void Deliver(SyphonFrameHandler handler)
    {
        if (!HasNewFrame)
        {
            return;
        }

        using NSAutoreleasePool pool = new();
        if (!TryReceive(out SyphonFrame frame))
        {
            return;
        }

        using (frame)
        {
            handler(in frame);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "An exception that leaves a native callback ends the process, so what the application's handler raised is logged instead."
    )]
    private void RaiseServerRetired()
    {
        try
        {
            ServerRetired?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error)
        {
            LogHandlerFailed(error, ServerName);
        }
    }

    [LoggerMessage(
        70,
        LogLevel.Information,
        "Syphon client connected to server \"{Name}\" of {Application} ({Id})"
    )]
    private partial void LogConnected(string name, string application, string id);

    [LoggerMessage(
        71,
        LogLevel.Warning,
        "Syphon server \"{Name}\" is not running; the client receives nothing ({Id})"
    )]
    private partial void LogUnreachable(string name, string id);

    [LoggerMessage(72, LogLevel.Information, "Syphon server \"{Name}\" retired ({Id})")]
    private partial void LogRetired(string name, string id);

    [LoggerMessage(73, LogLevel.Debug, "Syphon server {Id} is now \"{Name}\"")]
    private partial void LogRenamed(string name, string id);

    [LoggerMessage(
        74,
        LogLevel.Error,
        "A ServerRetired handler of the client of server \"{Name}\" failed"
    )]
    private partial void LogHandlerFailed(Exception error, string name);

    private sealed class Events(SyphonClient client) : IClientConnectionEvents
    {
        public void OnFrame() => _ = client._signal.Writer.TryWrite(item: true);

        public void OnRenamed(string name)
        {
            client.ServerName = name;
            client.LogRenamed(name, client.Server.Id);
        }

        public void OnServerRetired()
        {
            client.LogRetired(client.ServerName, client.Server.Id);
            _ = client._signal.Writer.TryWrite(item: true);
            client.RaiseServerRetired();
        }
    }
}
