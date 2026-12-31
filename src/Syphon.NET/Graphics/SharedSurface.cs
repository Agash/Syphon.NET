using System.Runtime.InteropServices;
using ObjCRuntime;

namespace Syphon.NET.Graphics;

/// <summary>
/// An IOSurface with several holders: the side that owns it, open frames and GPU work that is still running. The last
/// one to release it disposes it, so a frame keeps its surface when the server changes size or stops.
/// </summary>
internal sealed partial class SharedSurface
{
    private readonly Lock _gate = new();
    private IMTLTexture? _texture;
    private int _holders = 1;

    private SharedSurface(IOSurface.IOSurface surface) => Surface = surface;

    public IOSurface.IOSurface Surface { get; }

    public uint Id => Surface.SurfaceId;

    /// <summary>
    /// A surface another process finds by its ID, which is how every Syphon client gets a server's frames.
    /// </summary>
    public static SharedSurface CreateGlobal(int width, int height) =>
        new(new IOSurface.IOSurface(new GlobalSurfaceOptions(width, height)));

    /// <summary>The surface with an ID, from whichever process made it; null once it is gone.</summary>
    public static SharedSurface? Find(uint id)
    {
        // The lookup returns a reference of its own, which the wrapper takes over.
        nint handle = IOSurfaceLookup(id);
        return handle == 0
            ? null
            : new SharedSurface(
                Runtime.GetINativeObject<IOSurface.IOSurface>(handle, owns: true)
                    ?? throw new SyphonException($"IOSurface {id} could not be wrapped.")
            );
    }

    public bool HasSize(int width, int height) =>
        Surface.Width == width && Surface.Height == height;

    /// <summary>Adds a holder. The caller holds the surface already, or the lock of one that does.</summary>
    public SharedSurface Hold()
    {
        _ = Interlocked.Increment(ref _holders);
        return this;
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _holders) == 0)
        {
            _texture?.Dispose();
            Surface.Dispose();
        }
    }

    /// <summary>The surface as a texture of a device, made once and kept for the next frame.</summary>
    public IMTLTexture TextureOn(IMTLDevice device)
    {
        lock (_gate)
        {
            if (_texture is null || _texture.Device.Handle != device.Handle)
            {
                _texture?.Dispose();
                _texture = Surface.CreateBgraTexture(device);
            }

            return _texture;
        }
    }

    /// <safety>Takes a number and returns a reference or null; an ID nobody uses is answered with null.</safety>
    [LibraryImport("/System/Library/Frameworks/IOSurface.framework/IOSurface")]
    private static safe partial nint IOSurfaceLookup(uint surfaceId);
}
