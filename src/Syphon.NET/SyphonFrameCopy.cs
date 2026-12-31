using Syphon.NET.Graphics;

namespace Syphon.NET;

/// <summary>A copy of a frame in a surface of the client's own (<see cref="SyphonFrame.CopyAsync"/>).</summary>
public sealed class SyphonFrameCopy : IDisposable
{
    private readonly FrameCopier _copier;
    private IOSurface.IOSurface? _surface;

    internal SyphonFrameCopy(
        FrameCopier copier,
        IOSurface.IOSurface surface,
        long number,
        TimeSpan observedAt
    )
    {
        _copier = copier;
        _surface = surface;
        Width = (int)surface.Width;
        Height = (int)surface.Height;
        Number = number;
        ObservedAt = observedAt;
    }

    /// <summary>Gets the copy, 8-bit BGRA, valid until this is disposed.</summary>
    public IOSurface.IOSurface Surface
    {
        get
        {
            ObjectDisposedException.ThrowIf(_surface is null, this);
            return _surface;
        }
    }

    /// <summary>Gets the frame's width.</summary>
    public int Width { get; }

    /// <summary>Gets the frame's height.</summary>
    public int Height { get; }

    /// <summary>Gets the number the frame had (<see cref="SyphonFrame.Number"/>).</summary>
    public long Number { get; }

    /// <summary>Gets when the client took the frame (<see cref="SyphonFrame.ObservedAt"/>).</summary>
    public TimeSpan ObservedAt { get; }

    /// <summary>Makes a Metal texture over the copy, to read it with Metal.</summary>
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

    /// <summary>Gives the surface back to the client, which uses it for the next copy.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _surface, value: null) is { } surface)
        {
            _copier.Return(surface);
        }
    }
}
