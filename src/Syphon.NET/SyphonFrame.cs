using Syphon.NET.Graphics;

namespace Syphon.NET;

/// <summary>
/// A frame of a server: the server's own surface, marked in use until it is disposed. Syphon has no lock, so the server
/// may render its next frame into the surface meanwhile; read it promptly, or keep a copy with <see cref="CopyAsync"/>.
/// </summary>
public readonly ref struct SyphonFrame : IDisposable
{
    private readonly SyphonClient? _client;

    internal SyphonFrame(
        SyphonClient client,
        IOSurface.IOSurface surface,
        long number,
        bool isNew,
        TimeSpan observedAt
    )
    {
        _client = client;
        Surface = surface;
        Number = number;
        IsNew = isNew;
        ObservedAt = observedAt;
    }

    /// <summary>Gets the server's surface, 8-bit BGRA.</summary>
    public IOSurface.IOSurface Surface { get; }

    /// <summary>Gets the frame's width.</summary>
    public int Width => (int)Surface.Width;

    /// <summary>Gets the frame's height.</summary>
    public int Height => (int)Surface.Height;

    /// <summary>
    /// Gets the frame's place among those the server announced since the client connected, from 1. Syphon carries no number of
    /// its own.
    /// </summary>
    public long Number { get; }

    /// <summary>Gets a value indicating whether the server announced this frame since the client's previous one.</summary>
    public bool IsNew { get; }

    /// <summary>
    /// Gets when the client took the frame, on the monotonic clock of <see cref="SyphonClientOptions.TimeProvider"/>: the time
    /// its timestamps have counted from zero. Syphon carries no capture time.
    /// </summary>
    public TimeSpan ObservedAt { get; }

    /// <summary>Makes a Metal texture over the frame, to read it with Metal.</summary>
    /// <param name="device">The device to read on.</param>
    /// <returns>The texture; dispose it when the reading is encoded.</returns>
    public IMTLTexture CreateTexture(IMTLDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return Surface.CreateBgraTexture(device);
    }

    /// <summary>Copies the frame's pixels into memory, 8-bit BGRA rows without gaps.</summary>
    /// <param name="destination">At least width x height x 4 bytes.</param>
    /// <returns>The bytes copied.</returns>
    public int CopyPixelsTo(Span<byte> destination) => Surface.ReadPixels(destination);

    /// <summary>
    /// Copies the frame on the GPU into a surface of the client's own, to keep it. The frame can be disposed as soon as
    /// this returns; the copy holds what the surface shows when the GPU gets to it.
    /// </summary>
    /// <returns>The copy, once the GPU has made it.</returns>
    public Task<SyphonFrameCopy> CopyAsync() =>
        (_client ?? throw new InvalidOperationException("The frame was not received.")).CopyAsync(
            in this
        );

    /// <summary>Releases the frame.</summary>
    public void Dispose() => _client?.EndFrame(Number);
}
