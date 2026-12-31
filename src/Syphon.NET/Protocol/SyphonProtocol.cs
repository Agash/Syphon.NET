namespace Syphon.NET.Protocol;

/// <summary>The names and keys of the Syphon protocol (SyphonPrivate.h, SyphonPrivate.m).</summary>
internal static class SyphonProtocol
{
    // The distributed notifications. Servers announce, update and retire themselves, and answer a request to announce
    // themselves, which is how a directory finds the ones already running.
    public const string AnnounceRequest = "info.v002.Syphon.ServerAnnounceRequest";
    public const string Announce = "info.v002.Syphon.ServerAnnounce";
    public const string Retire = "info.v002.Syphon.ServerRetire";
    public const string Update = "info.v002.Syphon.ServerUpdate";

    // The keys of a server's description, which every notification but the request carries.
    public const string IdKey = "SyphonServerDescriptionUUIDKey";
    public const string NameKey = "SyphonServerDescriptionNameKey";
    public const string ApplicationNameKey = "SyphonServerDescriptionAppNameKey";
    public const string DictionaryVersionKey = "SyphonServerDescriptionDictionaryVersionKey";
    public const string SurfacesKey = "SyphonServerDescriptionSurfacesKey";
    public const string SurfaceTypeKey = "SyphonSurfaceType";
    public const string SurfaceTypeIOSurface = "SyphonSurfaceTypeIOSurface";
    public const uint DictionaryVersion = 0;

    /// <summary>
    /// How long servers have to answer a request before a directory drops them
    /// (<c>kSyphonServerDirectoryAnnounceTimeout</c>).
    /// </summary>
    public static readonly TimeSpan AnnounceTimeout = TimeSpan.FromSeconds(6);

    private const string Identifier = "info.v002.Syphon";

    /// <summary>
    /// A new ID for a server or client, in the form of the framework's <c>SyphonCreateUUIDString</c>. It is also the name
    /// of its message port.
    /// </summary>
    public static string CreateId() =>
        $"{Identifier}.{Guid.NewGuid().ToString("D").ToUpperInvariant()}";
}
