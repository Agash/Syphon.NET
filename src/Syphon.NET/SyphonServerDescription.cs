using System.Diagnostics.CodeAnalysis;
using Syphon.NET.Protocol;

namespace Syphon.NET;

/// <summary>
/// A Syphon server as it describes itself: what a directory lists and what a client connects with. The ID stays the same
/// while the server runs; the name can change.
/// </summary>
public sealed record SyphonServerDescription
{
    internal SyphonServerDescription(
        string id,
        string name,
        string applicationName,
        bool sharesIOSurfaces
    )
    {
        Id = id;
        Name = name;
        ApplicationName = applicationName;
        SharesIOSurfaces = sharesIOSurfaces;
    }

    /// <summary>Gets the server's identity.</summary>
    public string Id { get; }

    /// <summary>Gets the server's name, which is often empty when the application's name says enough.</summary>
    public string Name { get; }

    /// <summary>Gets the name of the application the server runs in.</summary>
    public string ApplicationName { get; }

    /// <summary>Gets a value indicating whether the server shares IOSurfaces, the only kind of surface Syphon has.</summary>
    public bool SharesIOSurfaces { get; }

    /// <summary>
    /// Reads a description another process exported with <see cref="ToPropertyList"/>, to connect without a directory.
    /// </summary>
    /// <param name="propertyList">The property list, binary or XML.</param>
    /// <returns>The description.</returns>
    /// <exception cref="FormatException">The bytes are no server description.</exception>
    public static SyphonServerDescription FromPropertyList(ReadOnlySpan<byte> propertyList) =>
        TryFromPropertyList(propertyList, out SyphonServerDescription? server)
            ? server
            : throw new FormatException("The data is not a Syphon server description.");

    /// <summary>
    /// Reads a description another process exported with <see cref="ToPropertyList"/>, if it is one.
    /// </summary>
    /// <param name="propertyList">The property list, binary or XML.</param>
    /// <param name="server">The description.</param>
    /// <returns>Whether the bytes are a server description.</returns>
    public static bool TryFromPropertyList(
        ReadOnlySpan<byte> propertyList,
        [NotNullWhen(true)] out SyphonServerDescription? server
    )
    {
        using var data = NSData.FromArray(propertyList.ToArray());
        NSPropertyListFormat format = NSPropertyListFormat.Binary;
        using NSObject? read = NSPropertyListSerialization.PropertyListWithData(
            data,
            ref format,
            out _
        );
        server = null;
        return read is NSDictionary dictionary
            && ServerDescriptionDictionary.TryRead(dictionary, out server);
    }

    /// <summary>
    /// The description as a binary property list, which another process reads with <see cref="FromPropertyList"/> to
    /// connect without a directory. The Syphon framework's clients take the same dictionary.
    /// </summary>
    /// <returns>The property list.</returns>
    public byte[] ToPropertyList()
    {
        using NSDictionary dictionary = ServerDescriptionDictionary.Create(this);
        using NSData? data = NSPropertyListSerialization.DataWithPropertyList(
            dictionary,
            NSPropertyListFormat.Binary,
            out NSError? error
        );
        using (error)
        {
            return data?.ToArray()
                ?? throw new SyphonException(
                    $"The description could not be serialized: {error?.LocalizedDescription}"
                );
        }
    }

    /// <summary>The application's and the server's name, as a list shows them.</summary>
    /// <returns>Both names, or the one that is not empty.</returns>
    public override string ToString() =>
        (ApplicationName, Name) switch
        {
            (_, "") => ApplicationName,
            ("", _) => Name,
            _ => $"{ApplicationName}: {Name}",
        };
}
