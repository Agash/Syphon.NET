namespace Syphon.NET.Tests;

/// <summary>The Metal device of the computer and what the tests render with.</summary>
internal sealed class Gpu : IDisposable
{
    // SAFETY: Metal copies the pixels, which are pinned for the call and as long as the region they fill.
    private Gpu(IMTLDevice device)
    {
        Device = device;
        // ! Only a device that is lost gives no queue.
        Queue = device.CreateCommandQueue()!;
    }

    public IMTLDevice Device { get; }

    public IMTLCommandQueue Queue { get; }

    public static Gpu OpenOrSkip() =>
        new(
            MTLDevice.SystemDefault
                ?? throw new AssertInconclusiveException("This computer has no Metal device.")
        );

    public IMTLTexture CreateTexture(
        int width,
        int height,
        MTLPixelFormat format = MTLPixelFormat.BGRA8Unorm
    )
    {
        using var descriptor = MTLTextureDescriptor.CreateTexture2DDescriptor(
            format,
            (nuint)width,
            (nuint)height,
            mipmapped: false
        );

        // ! Only a computer out of memory gives no texture of this size.
        return Device.CreateTexture(descriptor)!;
    }

    public IMTLTexture CreateTexture(
        byte[] pixels,
        int width = Frames.Width,
        int height = Frames.Height
    )
    {
        IMTLTexture texture = CreateTexture(width, height);
        unsafe
        {
            fixed (byte* data = pixels)
            {
                texture.ReplaceRegion(
                    new MTLRegion(new MTLOrigin(0, 0, 0), new MTLSize(width, height, 1)),
                    0,
                    (nint)data,
                    (nuint)(width * 4)
                );
            }
        }

        return texture;
    }

    public void Dispose()
    {
        Queue.Dispose();
        Device.Dispose();
    }
}
