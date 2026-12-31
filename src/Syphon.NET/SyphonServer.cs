using System.Diagnostics.CodeAnalysis;
using Syphon.NET.Graphics;
using Syphon.NET.Protocol;

namespace Syphon.NET;

/// <summary>
/// Shares frames with other applications as IOSurfaces. OBS, Resolume, MadMapper and other Syphon applications list it
/// by its name and application.
/// </summary>
/// <remarks>
/// <para>
/// Frames are 8-bit BGRA, as every Syphon server's are. The server has one surface and every frame is rendered into it; a
/// client reads the same surface, so publishing costs no copy between processes.
/// </para>
/// <para>
/// Frames are top row first, as Metal lays out a texture and as the Syphon framework's Metal server publishes them.
/// Clients that read surfaces through OpenGL, such as OBS, show them upside down; in OBS, Transform, Flip Vertical turns
/// the source upright.
/// </para>
/// <para>
/// Directories started after the server find it by asking servers to announce themselves, which it hears through the main
/// thread's run loop: an AppKit or MAUI application serves it, a console host serves it with
/// <see cref="SyphonMainLoop"/>.
/// </para>
/// </remarks>
[SuppressMessage(
    "Usage",
    "CA2213:Disposable fields should be disposed",
    Justification = "Ending the activity releases it (EndActivity)."
)]
public sealed partial class SyphonServer : IDisposable
{
    // Signals of rendered frames arrive on its thread, for every server of the process.
    private static readonly Lazy<MTLSharedEventListener> _renderedFrames = new(static () => new());

    // Helper tools and console programs are no running application; they go by their process.
    private static readonly Lazy<string> _applicationName = new(static () =>
        NSRunningApplication.CurrentApplication.LocalizedName
        ?? NSProcessInfo.ProcessInfo.ProcessName
    );

    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly string _id = SyphonProtocol.CreateId();
    private readonly bool _isPrivate;
    private readonly ServerConnection _connection;
    private readonly NSObject _activity;
    private readonly IDisposable? _notifications;
    private SharedSurface? _surface;
    private long _surfaceNumber;
    private long _publishedSurface;
    private long _framesBegun;
    private long _openFrame;
    private long _framesPublished;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="SyphonServer"/> class and starts it.</summary>
    /// <param name="name">The name clients see; it can be empty when the application's name says enough.</param>
    /// <param name="options">How the server presents itself.</param>
    /// <exception cref="SyphonException">The server's message port could not be opened.</exception>
    public SyphonServer(string name, SyphonServerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        options ??= new SyphonServerOptions();
        _logger = options.LoggerFactory.CreateLogger<SyphonServer>();
        _isPrivate = options.IsPrivate;
        Name = name;
        _connection = new ServerConnection(_id, OnClientsChanged);

        // A process that serves is kept out of App Nap and automatic termination, as the framework does.
        _activity = NSProcessInfo.ProcessInfo.BeginActivity(
            NSActivityOptions.AutomaticTerminationDisabled | NSActivityOptions.Background,
            _id
        );

        if (!_isPrivate)
        {
            LiveServers.Add(_id);
            _notifications = NotificationHub.Subscribe(OnNotification);
            Broadcast(SyphonProtocol.Announce);
        }

        LogStarted(name, _id, _isPrivate);
    }

    /// <summary>
    /// Raised when the first client connects (<see langword="true"/>) and when the last one leaves
    /// (<see langword="false"/>), on a thread of the library's.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1003:Use generic event handler instances",
        Justification = "The event hands over one value, and EventHandler<T> takes any type: a class around it would only be unwrapped again."
    )]
    public event EventHandler<bool>? ClientsChanged;

    /// <summary>Gets or sets the name clients see. Setting it tells clients and directories.</summary>
    public string Name
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                field = value;
            }

            // Null while the constructor names the server, before anyone knows it.
            if (_connection is null)
            {
                return;
            }

            LogRenamed(value, _id);
            _connection.SetName(value);
            if (!_isPrivate)
            {
                Broadcast(SyphonProtocol.Update);
            }
        }
    }

    /// <summary>Gets what directories list, and what a client connects with.</summary>
    public SyphonServerDescription Description =>
        new(_id, Name, _applicationName.Value, sharesIOSurfaces: true);

    /// <summary>Gets a value indicating whether any client is connected.</summary>
    public bool HasClients => _connection.HasClients;

    /// <summary>
    /// Takes the server's surface for the application to render the next frame into, with no copy.
    /// <see cref="SyphonServerFrame.Publish()"/> publishes it. Syphon has no lock: clients may read the surface while it
    /// is written, so render in one GPU submission and publish when that completes.
    /// </summary>
    /// <param name="width">The frame's width. Another size than the last frame's makes a new surface.</param>
    /// <param name="height">The frame's height.</param>
    /// <returns>The open frame.</returns>
    /// <exception cref="InvalidOperationException">The previous frame is still open.</exception>
    public SyphonServerFrame BeginFrame(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        lock (_gate)
        {
            SharedSurface surface = SurfaceFor(width, height);
            _openFrame = ++_framesBegun;
            return new SyphonServerFrame(this, surface, _openFrame);
        }
    }

    /// <summary>
    /// Publishes a copy of a Metal texture as the next frame. The copy is encoded into the application's command buffer,
    /// and clients are told of the frame when that completes.
    /// </summary>
    /// <param name="texture">The frame, 8-bit BGRA.</param>
    /// <param name="commandBuffer">
    /// A command buffer on the texture's device that is not committed yet; the application commits it.
    /// </param>
    /// <param name="region">
    /// The part of the texture that is the frame, its origin at the top left; the whole texture when null.
    /// </param>
    /// <param name="flipped">
    /// Whether the texture's rows are bottom first, as an OpenGL-style renderer leaves them. The copy turns the frame
    /// over then, so clients see it upright.
    /// </param>
    /// <exception cref="InvalidOperationException">A frame is still open.</exception>
    public void PublishTexture(
        IMTLTexture texture,
        IMTLCommandBuffer commandBuffer,
        MTLRegion? region = null,
        bool flipped = false
    )
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(commandBuffer);
        if (
            texture.PixelFormat is not (MTLPixelFormat.BGRA8Unorm or MTLPixelFormat.BGRA8Unorm_sRGB)
        )
        {
            throw new ArgumentException(
                $"Syphon frames are 8-bit BGRA; the texture is {texture.PixelFormat}.",
                nameof(texture)
            );
        }

        MTLSize whole = new((nint)texture.Width, (nint)texture.Height, 1);
        MTLRegion frame = region ?? new MTLRegion(new MTLOrigin(0, 0, 0), whole);
        if (!IsInside(frame, whole))
        {
            throw new ArgumentOutOfRangeException(
                nameof(region),
                "The region is not inside the texture."
            );
        }

        SharedSurface surface;
        long surfaceNumber;
        lock (_gate)
        {
            surface = SurfaceFor((int)frame.Size.Width, (int)frame.Size.Height).Hold();
            surfaceNumber = _surfaceNumber;
        }

        try
        {
            IMTLTexture target = surface.TextureOn(texture.Device);
            if (flipped)
            {
                commandBuffer.CopyRegionFlipped(texture, frame, target);
            }
            else
            {
                commandBuffer.CopyRegion(texture, frame, target);
            }
        }
        catch
        {
            surface.Release();
            throw;
        }

        commandBuffer.AddCompletedHandler(completed =>
        {
            if (completed.Status == MTLCommandBufferStatus.Error)
            {
                // The copy did not happen; clients keep the previous frame.
                LogCopyFailed(Name, completed.Error?.LocalizedDescription);
                surface.Release();
            }
            else
            {
                Publish(surface, surfaceNumber);
            }
        });
    }

    /// <summary>Publishes pixels from memory as the next frame, copied into the server's surface.</summary>
    /// <param name="pixels">The frame's rows, 8-bit BGRA, top row first.</param>
    /// <param name="width">The frame's width.</param>
    /// <param name="height">The frame's height.</param>
    /// <param name="stride">The bytes from one row to the next; null when the rows are tightly packed.</param>
    /// <exception cref="InvalidOperationException">A frame is still open.</exception>
    public void PublishPixels(ReadOnlySpan<byte> pixels, int width, int height, int? stride = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int rowBytes = checked(width * SurfacePixels.BytesPerPixel);
        int step = stride ?? rowBytes;
        ArgumentOutOfRangeException.ThrowIfLessThan(step, rowBytes, nameof(stride));
        if (pixels.Length < ((long)step * (height - 1)) + rowBytes)
        {
            throw new ArgumentException(
                "There are fewer pixels than the frame's size needs.",
                nameof(pixels)
            );
        }

        SharedSurface surface;
        long surfaceNumber;
        lock (_gate)
        {
            surface = SurfaceFor(width, height).Hold();
            surfaceNumber = _surfaceNumber;
        }

        try
        {
            surface.Surface.WritePixels(pixels, step);
        }
        catch
        {
            surface.Release();
            throw;
        }

        Publish(surface, surfaceNumber);
    }

    /// <summary>
    /// Stops the server and tells clients and directories. Frames the GPU still renders are not published any more.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _openFrame = 0;
            _surface?.Release();
            _surface = null;
        }

        _notifications?.Dispose();
        _connection.Dispose();
        if (!_isPrivate)
        {
            Broadcast(SyphonProtocol.Retire);
            LiveServers.Remove(_id);
        }

        NSProcessInfo.ProcessInfo.EndActivity(_activity);
        LogRetired(Name, _id, _framesPublished);
    }

    internal void PublishFrame(long number)
    {
        (SharedSurface surface, long surfaceNumber) = TakeFrame(number);
        Publish(surface, surfaceNumber);
    }

    // Published from Metal's listener thread once the GPU signals; nothing waits for it.
    internal void PublishFrame(long number, IMTLSharedEvent rendered, ulong value)
    {
        (SharedSurface surface, long surfaceNumber) = TakeFrame(number);
        rendered.NotifyListener(_renderedFrames.Value, value, (_, _) =>
            Publish(surface, surfaceNumber)
        );
    }

    internal void EndFrame(long number)
    {
        lock (_gate)
        {
            if (_openFrame == number)
            {
                _openFrame = 0;
            }
        }
    }

    private static bool IsInside(MTLRegion region, MTLSize size) =>
        region.Origin.X >= 0
        && region.Origin.Y >= 0
        && region.Size.Width > 0
        && region.Size.Height > 0
        && region.Size.Width <= size.Width - region.Origin.X
        && region.Size.Height <= size.Height - region.Origin.Y;

    private (SharedSurface Surface, long Number) TakeFrame(long number)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_openFrame != number || _surface is null)
            {
                throw new InvalidOperationException("The frame has ended already.");
            }

            _openFrame = 0;
            return (_surface.Hold(), _surfaceNumber);
        }
    }

    // Tells clients of a frame that is whole, and releases the hold on its surface. A frame that took so long that one
    // of a newer size is out already is dropped: clients have left its surface.
    private void Publish(SharedSurface surface, long surfaceNumber)
    {
        bool isNewSurface = false;
        lock (_gate)
        {
            if (!_disposed && surfaceNumber >= _publishedSurface)
            {
                _publishedSurface = surfaceNumber;
                _framesPublished++;
                isNewSurface = _connection.PublishFrame(surface.Id);
            }
        }

        if (isNewSurface)
        {
            LogSurface(Name, surface.Id);
        }

        surface.Release();
    }

    // Called holding the lock.
    private SharedSurface SurfaceFor(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_openFrame != 0)
        {
            throw new InvalidOperationException("A frame is open; publish or dispose it first.");
        }

        if (_surface?.HasSize(width, height) != true)
        {
            var surface = SharedSurface.CreateGlobal(width, height);
            _surface?.Release();
            _surface = surface;
            _surfaceNumber++;
        }

        return _surface;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "An exception that leaves a native callback ends the process, so what the application's handler raised is logged instead."
    )]
    private void OnClientsChanged(bool hasClients)
    {
        LogClientsChanged(Name, hasClients);
        try
        {
            ClientsChanged?.Invoke(this, hasClients);
        }
        catch (Exception error)
        {
            LogHandlerFailed(error, Name);
        }
    }

    // A directory asks servers to announce themselves.
    private void OnNotification(string notification, NSDictionary? description)
    {
        if (
            string.Equals(notification, SyphonProtocol.AnnounceRequest, StringComparison.Ordinal)
            && !_disposed
        )
        {
            Broadcast(SyphonProtocol.Announce);
        }
    }

    private void Broadcast(string notification)
    {
        using NSDictionary description = ServerDescriptionDictionary.Create(Description);
        NotificationHub.Post(notification, _id, description);
    }

    [LoggerMessage(
        50,
        LogLevel.Information,
        "Syphon server \"{Name}\" started ({Id}, private: {IsPrivate})"
    )]
    private partial void LogStarted(string name, string id, bool isPrivate);

    [LoggerMessage(51, LogLevel.Debug, "Syphon server \"{Name}\" publishes in surface {SurfaceId}")]
    private partial void LogSurface(string name, uint surfaceId);

    [LoggerMessage(52, LogLevel.Debug, "Syphon server \"{Name}\" has clients: {HasClients}")]
    private partial void LogClientsChanged(string name, bool hasClients);

    [LoggerMessage(53, LogLevel.Information, "Syphon server {Id} renamed to \"{Name}\"")]
    private partial void LogRenamed(string name, string id);

    [LoggerMessage(
        54,
        LogLevel.Information,
        "Syphon server \"{Name}\" retired after {Frames} frames ({Id})"
    )]
    private partial void LogRetired(string name, string id, long frames);

    [LoggerMessage(
        55,
        LogLevel.Error,
        "Syphon server \"{Name}\" did not publish a frame: its GPU copy failed ({Reason})"
    )]
    private partial void LogCopyFailed(string name, string? reason);

    [LoggerMessage(
        56,
        LogLevel.Error,
        "A ClientsChanged handler of Syphon server \"{Name}\" failed"
    )]
    private partial void LogHandlerFailed(Exception error, string name);
}
