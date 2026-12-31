namespace Syphon.NET.Protocol;

/// <summary>A message's payload, archived with NSKeyedArchiver as the framework's messages are.</summary>
internal static class MessageArchive
{
    // Payloads are strings (client and server names) and numbers (surface IDs). Nothing else is accepted from another
    // process.
    private static readonly Type[] _allowed = [typeof(NSString), typeof(NSNumber)];

    public static NSData Encode(NSObject payload)
    {
        NSData? data = NSKeyedArchiver.GetArchivedData(
            payload,
            requiresSecureCoding: true,
            out NSError? error
        );
        using (error)
        {
            return data
                ?? throw new SyphonException(
                    $"A Syphon message could not be archived: {error?.LocalizedDescription}"
                );
        }
    }

    /// <summary>The payload, or null for a message without one and for anything that is no Syphon payload.</summary>
    public static NSObject? Decode(NSData? data) =>
        data is null || data.Length == 0
            ? null
            : NSKeyedUnarchiver.GetUnarchivedObject(_allowed, data, out _);
}
