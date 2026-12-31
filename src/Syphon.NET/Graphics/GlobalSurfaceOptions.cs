namespace Syphon.NET.Graphics;

/// <summary>
/// The properties of a server's surface. <c>kIOSurfaceIsGlobal</c> is deprecated and missing from Microsoft's binding,
/// but it is what lets another process find the surface by its ID.
/// </summary>
internal sealed class GlobalSurfaceOptions : IOSurface.IOSurfaceOptions
{
    public GlobalSurfaceOptions(int width, int height)
    {
        Width = width;
        Height = height;
        PixelFormat = SurfacePixels.Bgra;
        BytesPerElement = SurfacePixels.BytesPerPixel;
        using NSString isGlobal = new("IOSurfaceIsGlobal");
        SetBooleanValue(isGlobal, value: true);
    }
}
