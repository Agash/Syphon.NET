using Syphon.NET.Graphics;

namespace Syphon.NET;

/// <summary>The server's surface, taken to render the next frame into (<see cref="SyphonServer.BeginFrame"/>).</summary>
public readonly ref struct SyphonServerFrame : IDisposable
{
    private readonly SyphonServer? _server;
    private readonly long _number;

    internal SyphonServerFrame(SyphonServer server, SharedSurface surface, long number)
    {
        _server = server;
        _number = number;
        Surface = surface.Surface;
    }

    /// <summary>Gets the surface to render into, 8-bit BGRA, at the frame's size.</summary>
    public IOSurface.IOSurface Surface { get; }

    /// <summary>Gets the frame's width.</summary>
    public int Width => (int)Surface.Width;

    /// <summary>Gets the frame's height.</summary>
    public int Height => (int)Surface.Height;

    private SyphonServer Server =>
        _server ?? throw new InvalidOperationException("The frame was not opened.");

    /// <summary>Makes a Metal texture over the surface, to render the frame with Metal.</summary>
    /// <param name="device">The device to render on.</param>
    /// <returns>The texture; dispose it when the rendering is encoded.</returns>
    public IMTLTexture CreateTexture(IMTLDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return Surface.CreateBgraTexture(device);
    }

    /// <summary>Publishes the frame, whose rendering has finished.</summary>
    /// <exception cref="InvalidOperationException">The frame has ended already.</exception>
    public void Publish() => Server.PublishFrame(_number);

    /// <summary>
    /// Publishes the frame once the GPU work that renders it signals an event, without waiting for it. Syphon has no lock
    /// on its surface, so clients are told of a frame only when it is whole.
    /// </summary>
    /// <param name="rendered">An event the rendering work signals, on the device that renders.</param>
    /// <param name="value">The value it signals once the frame is rendered.</param>
    /// <exception cref="InvalidOperationException">The frame has ended already.</exception>
    public void Publish(IMTLSharedEvent rendered, ulong value)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        Server.PublishFrame(_number, rendered, value);
    }

    /// <summary>Ends the frame; clients are not told of one that was not published.</summary>
    public void Dispose() => _server?.EndFrame(_number);
}
