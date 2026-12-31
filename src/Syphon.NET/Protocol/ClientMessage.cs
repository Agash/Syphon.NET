namespace Syphon.NET.Protocol;

/// <summary>What a server sends to a client.</summary>
internal enum ClientMessage : uint
{
    /// <summary>The payload is the server's new name, a string.</summary>
    UpdateServerName = 0,

    /// <summary>A frame is complete. There is no payload.</summary>
    NewFrame = 1,

    /// <summary>The payload is the ID of the IOSurface frames are in from now on, an unsigned 32-bit number.</summary>
    UpdateSurfaceId = 2,

    /// <summary>The server stops. There is no payload.</summary>
    RetireServer = 3,
}
