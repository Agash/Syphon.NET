namespace Syphon.NET.Protocol;

/// <summary>
/// What a server does, as its client's connection reports it: on the messaging queue, or on the main thread for a server
/// that stopped. Implementations do not throw.
/// </summary>
internal interface IClientConnectionEvents
{
    void OnFrame();

    void OnRenamed(string name);

    void OnServerRetired();
}
