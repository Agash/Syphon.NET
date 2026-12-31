using System.Buffers.Binary;

namespace Syphon.NET.Tests;

/// <summary>Frames the tests and the framework peer publish: BGRA rows whose first pixel is the frame's number.</summary>
internal static class Frames
{
    // SAFETY: rows are read and written inside the size a locked surface reports.
    public const int Width = 64;
    public const int Height = 48;

    public static byte[] Pattern(uint frame, int width = Width, int height = Height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Span<byte> pixel = pixels.AsSpan(((y * width) + x) * 4, 4);
                pixel[0] = (byte)((x * 7) + (frame * 29));
                pixel[1] = (byte)((y * 13) + (frame * 31));
                pixel[2] = (byte)((x ^ y) + (frame * 37));
                pixel[3] = byte.MaxValue;
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(pixels, frame);
        return pixels;
    }

    public static uint Index(ReadOnlySpan<byte> pixels) =>
        BinaryPrimitives.ReadUInt32LittleEndian(pixels);

    public static byte[] Read(in SyphonFrame frame)
    {
        byte[] pixels = new byte[frame.Width * frame.Height * 4];
        Assert.AreEqual(pixels.Length, frame.CopyPixelsTo(pixels));
        return pixels;
    }

    public static byte[] Read(IOSurface.IOSurface surface)
    {
        int rowBytes = (int)surface.Width * 4;
        byte[] pixels = new byte[rowBytes * (int)surface.Height];
        Assert.AreEqual(0, surface.Lock(IOSurface.IOSurfaceLockOptions.ReadOnly));
        for (int y = 0; y < (int)surface.Height; y++)
        {
            Row(surface, y, rowBytes).CopyTo(pixels.AsSpan(y * rowBytes));
        }

        Assert.AreEqual(0, surface.Unlock(IOSurface.IOSurfaceLockOptions.ReadOnly));
        return pixels;
    }

    public static void Write(IOSurface.IOSurface surface, ReadOnlySpan<byte> pixels)
    {
        int rowBytes = (int)surface.Width * 4;
        Assert.AreEqual(0, surface.Lock(default));
        for (int y = 0; y < (int)surface.Height; y++)
        {
            pixels.Slice(y * rowBytes, rowBytes).CopyTo(Row(surface, y, rowBytes));
        }

        Assert.AreEqual(0, surface.Unlock(default));
    }

    /// <summary>A server name no other test and no other run uses.</summary>
    public static string UniqueName(string what) => $"Syphon.NET {what} {Guid.NewGuid():N}";

    private static Span<byte> Row(IOSurface.IOSurface surface, int y, int length)
    {
        unsafe
        {
            return new Span<byte>((byte*)surface.BaseAddress + (y * surface.BytesPerRow), length);
        }
    }
}
