using System.Diagnostics.CodeAnalysis;

namespace Syphon.NET.Protocol;

/// <summary>A server's description in the form that travels in notifications and property lists.</summary>
internal static class ServerDescriptionDictionary
{
    /// <summary>The dictionary a server announces (<c>serverDescription</c> in SyphonServerBase.m).</summary>
    public static NSDictionary Create(SyphonServerDescription server)
    {
        NSMutableDictionary surface = [];
        if (server.SharesIOSurfaces)
        {
            surface[SyphonProtocol.SurfaceTypeKey] = new NSString(
                SyphonProtocol.SurfaceTypeIOSurface
            );
        }

        return new NSMutableDictionary
        {
            [SyphonProtocol.DictionaryVersionKey] = NSNumber.FromUInt32(
                SyphonProtocol.DictionaryVersion
            ),
            [SyphonProtocol.NameKey] = new NSString(server.Name),
            [SyphonProtocol.IdKey] = new NSString(server.Id),
            [SyphonProtocol.ApplicationNameKey] = new NSString(server.ApplicationName),
            [SyphonProtocol.SurfacesKey] = NSArray.FromNSObjects(surface),
        };
    }

    /// <summary>Reads a dictionary another application made; false when it names no server.</summary>
    public static bool TryRead(
        NSDictionary dictionary,
        [NotNullWhen(true)] out SyphonServerDescription? server
    )
    {
        server = Text(dictionary, SyphonProtocol.IdKey) is { Length: > 0 } id
            ? new SyphonServerDescription(
                id,
                Text(dictionary, SyphonProtocol.NameKey) ?? string.Empty,
                Text(dictionary, SyphonProtocol.ApplicationNameKey) ?? string.Empty,
                HasIOSurface(dictionary)
            )
            : null;
        return server is not null;
    }

    private static bool HasIOSurface(NSDictionary dictionary)
    {
        if (dictionary[SyphonProtocol.SurfacesKey] is not NSArray surfaces)
        {
            return false;
        }

        for (nuint i = 0; i < surfaces.Count; i++)
        {
            if (
                surfaces.GetItem<NSObject>(i) is NSDictionary surface
                && Text(surface, SyphonProtocol.SurfaceTypeKey)
                    is SyphonProtocol.SurfaceTypeIOSurface
            )
            {
                return true;
            }
        }

        return false;
    }

    private static string? Text(NSDictionary dictionary, string key) =>
        dictionary[key] is NSString text ? text : null;
}
