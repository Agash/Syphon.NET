using System.Diagnostics.CodeAnalysis;
using Syphon.NET.Graphics;

namespace Syphon.NET.Protocol;

/// <summary>
/// A client's side of the messaging (SyphonClientConnectionManager.m). It opens a port of its own, registers it at the
/// server's, and follows the surface and the frames the server names.
/// </summary>
/// <remarks>
/// A server tells its registered clients that it stops, but a registration is a message it reads later: one that stops
/// first never knows this client. The connection therefore also follows the notification every Syphon application sees.
/// </remarks>
internal sealed class ClientConnection : IDisposable
{
    private readonly Lock _gate = new();
    private readonly string _serverId;
    private readonly IClientConnectionEvents _events;
    private readonly MessageReceiver _receiver;
    private readonly MessageSender? _server;
    private readonly IDisposable _notifications;
    private uint _surfaceId;
    private SharedSurface? _surface;
    private long _frameNumber;
    private bool _serverRunning;

    /// <summary>Initializes a new instance of the <see cref="ClientConnection"/> class and registers it at a server.</summary>
    /// <param name="serverId">The server's ID, its port's name.</param>
    /// <param name="events">Told what the server does.</param>
    public ClientConnection(string serverId, IClientConnectionEvents events)
    {
        _serverId = serverId;
        _events = events;
        string id = SyphonProtocol.CreateId();
        _server = MessageSender.TryCreate(serverId);
        _serverRunning = _server is not null;
        _receiver = new MessageReceiver(id, OnMessage);
        _notifications = NotificationHub.Subscribe(OnNotification);
        Id = new NSString(id);
        _server?.Send((uint)ServerMessage.AddClientForInfo, Id);
        _server?.Send((uint)ServerMessage.AddClientForFrames, Id);
    }

    public bool IsServerRunning
    {
        get
        {
            lock (_gate)
            {
                return _serverRunning;
            }
        }
    }

    /// <summary>Gets the number of the server's current frame, counted from this client's first; 0 before that.</summary>
    public long FrameNumber
    {
        get
        {
            lock (_gate)
            {
                return _serverRunning ? _frameNumber : 0;
            }
        }
    }

    private NSString Id { get; }

    /// <summary>Holds the surface with the current frame; the caller releases it.</summary>
    public bool TryHoldFrame([NotNullWhen(true)] out SharedSurface? surface, out long frameNumber)
    {
        lock (_gate)
        {
            frameNumber = _frameNumber;
            surface = null;
            if (!_serverRunning || _frameNumber == 0 || _surfaceId == 0)
            {
                return false;
            }

            // Looked up when it is first wanted. A server that has already gone on to another surface may have freed
            // this one; its next message names the new one.
            _surface ??= SharedSurface.Find(_surfaceId);
            surface = _surface?.Hold();
            return surface is not null;
        }
    }

    /// <summary>Leaves the server. Nothing is reported once this returned, except to a caller inside a report.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _serverRunning = false;
            DropSurface();
        }

        _notifications.Dispose();
        _server?.Send((uint)ServerMessage.RemoveClientForFrames, Id);
        _server?.Send((uint)ServerMessage.RemoveClientForInfo, Id);
        _server?.Dispose();
        _receiver.Dispose();
        Id.Dispose();
    }

    /// <summary>A message as the port delivers it on the messaging queue.</summary>
    internal void OnMessage(uint type, NSObject? payload)
    {
        switch ((ClientMessage)type)
        {
            case ClientMessage.NewFrame:
                lock (_gate)
                {
                    if (!_serverRunning)
                    {
                        return;
                    }

                    _frameNumber++;
                }

                _events.OnFrame();
                break;
            case ClientMessage.UpdateSurfaceId when payload is NSNumber id:
                lock (_gate)
                {
                    _surfaceId = id.UInt32Value;
                    DropSurface();
                }

                break;
            case ClientMessage.UpdateServerName when payload is NSString name:
                if (IsServerRunning)
                {
                    _events.OnRenamed(name);
                }

                break;
            case ClientMessage.RetireServer:
                Retire();
                break;
            default:
                // A message of a later protocol, or one without the payload its type has.
                break;
        }
    }

    private void OnNotification(string name, NSDictionary? description)
    {
        if (
            string.Equals(name, SyphonProtocol.Retire, StringComparison.Ordinal)
            && description is not null
            && ServerDescriptionDictionary.TryRead(description, out SyphonServerDescription? server)
            && string.Equals(server.Id, _serverId, StringComparison.Ordinal)
        )
        {
            Retire();
        }
    }

    // Once, whichever of the server's message and the notification comes first.
    private void Retire()
    {
        lock (_gate)
        {
            if (!_serverRunning)
            {
                return;
            }

            _serverRunning = false;
            DropSurface();
        }

        _events.OnServerRetired();
    }

    // Called holding the lock.
    private void DropSurface()
    {
        _surface?.Release();
        _surface = null;
    }
}
