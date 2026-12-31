namespace Syphon.NET.Graphics;

/// <summary>
/// Copies frames on the GPU into surfaces of the client's own, and keeps a few of those for the next copies. Nothing
/// waits for the GPU: a copy's task completes when the GPU has made it.
/// </summary>
internal sealed class FrameCopier(IMTLDevice? device) : IDisposable
{
    private const int KeptSurfaces = 4;

    private readonly Lock _gate = new();
    private readonly Stack<IOSurface.IOSurface> _free = new();
    private IMTLCommandQueue? _queue;
    private bool _disposed;

    public async Task<IOSurface.IOSurface> CopyAsync(SharedSurface source)
    {
        (IMTLCommandQueue queue, IOSurface.IOSurface copy) = Rent(
            (int)source.Surface.Width,
            (int)source.Surface.Height
        );
        try
        {
            await CopyAsync(queue, source, copy).ConfigureAwait(false);
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    public void Return(IOSurface.IOSurface surface)
    {
        lock (_gate)
        {
            if (!_disposed && _free.Count < KeptSurfaces)
            {
                _free.Push(surface);
                return;
            }
        }

        surface.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Clear();
            _queue?.Dispose();
            _queue = null;
        }
    }

    private static async Task CopyAsync(
        IMTLCommandQueue queue,
        SharedSurface source,
        IOSurface.IOSurface copy
    )
    {
        TaskCompletionSource copied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IMTLTexture from = source.Surface.CreateBgraTexture(queue.Device);
        using IMTLTexture to = copy.CreateBgraTexture(queue.Device);
        using IMTLCommandBuffer commands = queue.CommandBuffer()
            ?? throw new SyphonException("The Metal command queue gave no command buffer.");
        commands.CopyRegion(
            from,
            new MTLRegion(new MTLOrigin(0, 0, 0), new MTLSize(copy.Width, copy.Height, 1)),
            to
        );
        commands.AddCompletedHandler(completed =>
        {
            if (completed.Status == MTLCommandBufferStatus.Error)
            {
                copied.SetException(
                    new SyphonException(
                        $"The GPU did not copy the frame: {completed.Error?.LocalizedDescription}"
                    )
                );
            }
            else
            {
                copied.SetResult();
            }
        });
        commands.Commit();
        await copied.Task.ConfigureAwait(false);
    }

    private static IOSurface.IOSurface Create(int width, int height) =>
        new(
            new IOSurface.IOSurfaceOptions
            {
                Width = width,
                Height = height,
                PixelFormat = SurfacePixels.Bgra,
                BytesPerElement = SurfacePixels.BytesPerPixel,
            }
        );

    private (IMTLCommandQueue Queue, IOSurface.IOSurface Surface) Rent(int width, int height)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, typeof(SyphonClient));
            _queue ??= CreateQueue();
            if (_free.Count > 0 && (_free.Peek().Width != width || _free.Peek().Height != height))
            {
                // The server changed its size; none of the kept surfaces fits any more.
                Clear();
            }

            return (
                _queue,
                _free.TryPop(out IOSurface.IOSurface? free) ? free : Create(width, height)
            );
        }
    }

    private IMTLCommandQueue CreateQueue() =>
        (
            device
            ?? MTLDevice.SystemDefault
            ?? throw new SyphonException("There is no Metal device to copy the frame on.")
        ).CreateCommandQueue()
        ?? throw new SyphonException("The Metal device gave no command queue.");

    private void Clear()
    {
        while (_free.TryPop(out IOSurface.IOSurface? surface))
        {
            surface.Dispose();
        }
    }
}
