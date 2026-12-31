using System.Globalization;

namespace Syphon.NET.Graphics;

/// <summary>What every Syphon surface holds, 8-bit BGRA, read and written from memory and as a texture.</summary>
internal static class SurfacePixels
{
    // SAFETY: a surface's memory is only touched between a lock that succeeded and its unlock, row by row, inside the
    // width, height and row length the surface reports.

    // kCVPixelFormatType_32BGRA, the characters 'BGRA'.
    public const uint Bgra = 0x42475241;
    public const int BytesPerPixel = 4;

    extension(IOSurface.IOSurface surface)
    {
        /// <summary>A texture over the surface, to read and to render into.</summary>
        public IMTLTexture CreateBgraTexture(IMTLDevice device)
        {
            using var descriptor = MTLTextureDescriptor.CreateTexture2DDescriptor(
                MTLPixelFormat.BGRA8Unorm,
                (nuint)surface.Width,
                (nuint)surface.Height,
                mipmapped: false
            );
            descriptor.Usage =
                MTLTextureUsage.ShaderRead
                | MTLTextureUsage.ShaderWrite
                | MTLTextureUsage.RenderTarget;
            descriptor.StorageMode = MTLStorageMode.Shared;
            return device.CreateTexture(descriptor, surface, 0)
                ?? throw new SyphonException("The IOSurface could not back a Metal texture.");
        }

        /// <summary>Copies rows from memory into the surface, which has the size of the rows.</summary>
        public void WritePixels(ReadOnlySpan<byte> pixels, int stride)
        {
            int rowBytes = (int)surface.Width * BytesPerPixel;
            int targetStride = (int)surface.BytesPerRow;
            Check(surface.Lock(default), "locked");
            try
            {
                for (int y = 0; y < (int)surface.Height; y++)
                {
                    pixels
                        .Slice(y * stride, rowBytes)
                        .CopyTo(Row(surface, y, targetStride, rowBytes));
                }
            }
            finally
            {
                Check(surface.Unlock(default), "unlocked");
            }
        }

        /// <summary>Copies the surface into memory, its rows tightly packed, and returns how many bytes that are.</summary>
        public int ReadPixels(Span<byte> destination)
        {
            int rowBytes = (int)surface.Width * BytesPerPixel;
            int height = (int)surface.Height;
            int length = checked(rowBytes * height);
            if (destination.Length < length)
            {
                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The frame is {length} bytes; the destination holds {destination.Length}."
                    ),
                    nameof(destination)
                );
            }

            int sourceStride = (int)surface.BytesPerRow;
            Check(surface.Lock(IOSurface.IOSurfaceLockOptions.ReadOnly), "locked");
            try
            {
                for (int y = 0; y < height; y++)
                {
                    Row(surface, y, sourceStride, rowBytes).CopyTo(destination[(y * rowBytes)..]);
                }
            }
            finally
            {
                Check(surface.Unlock(IOSurface.IOSurfaceLockOptions.ReadOnly), "unlocked");
            }

            return length;
        }
    }

    private static Span<byte> Row(IOSurface.IOSurface surface, int y, int stride, int length)
    {
        unsafe
        {
            return new Span<byte>((byte*)surface.BaseAddress + ((nint)y * stride), length);
        }
    }

    private static void Check(int result, string what)
    {
        if (result != 0)
        {
            throw new SyphonException($"The IOSurface could not be {what} (0x{result:x8}).");
        }
    }
}
