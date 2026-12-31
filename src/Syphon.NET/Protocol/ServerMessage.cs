namespace Syphon.NET.Protocol;

/// <summary>What a client sends to a server; the payload is the name of the client's port.</summary>
internal enum ServerMessage : uint
{
    AddClientForInfo = 0,
    AddClientForFrames = 1,
    RemoveClientForInfo = 2,
    RemoveClientForFrames = 3,
}
