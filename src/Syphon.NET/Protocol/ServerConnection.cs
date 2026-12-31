using System.Diagnostics.CodeAnalysis;

namespace Syphon.NET.Protocol;

/// <summary>
/// A server's side of the messaging (SyphonServerConnectionManager.m). Clients register at the server's port, for
/// information (a new surface, a new name, the end) and for frames (a message for each one).
/// </summary>
internal sealed class ServerConnection : IDisposable
{
    // How long the end waits for the goodbyes to leave; a client that hangs does not hold up the application.
    private static readonly TimeSpan _goodbyeTimeout = TimeSpan.FromSeconds(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Client> _clients = [with(StringComparer.Ordinal)];
    private readonly Action<bool> _clientsChanged;
    private readonly MessageReceiver _receiver;
    private uint _surfaceId;
    private bool _hasClients;
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="ServerConnection"/> class and opens the server's port.</summary>
    /// <param name="serverId">The server's ID, the port's name.</param>
    /// <param name="clientsChanged">
    /// Told when the first client arrives and when the last one leaves, on the messaging queue or by
    /// <see cref="Dispose"/>. It does not throw.
    /// </param>
    public ServerConnection(string serverId, Action<bool> clientsChanged)
    {
        _clientsChanged = clientsChanged;
        _receiver = new MessageReceiver(serverId, OnMessage);
    }

    public bool HasClients
    {
        get
        {
            lock (_gate)
            {
                return _hasClients;
            }
        }
    }

    /// <summary>Tells clients of a frame, and before it of the surface it is in when that is another one.</summary>
    /// <returns>Whether the surface is another one.</returns>
    public bool PublishFrame(uint surfaceId)
    {
        lock (_gate)
        {
            bool isNewSurface = surfaceId != _surfaceId;
            _surfaceId = surfaceId;
            if (isNewSurface)
            {
                using var id = NSNumber.FromUInt32(surfaceId);
                SendInfo(ClientMessage.UpdateSurfaceId, id);
            }

            foreach (Client client in _clients.Values)
            {
                if (client.WantsFrames)
                {
                    client.Sender.Send((uint)ClientMessage.NewFrame);
                }
            }

            return isNewSurface;
        }
    }

    public void SetName(string name)
    {
        using NSString payload = new(name);
        lock (_gate)
        {
            SendInfo(ClientMessage.UpdateServerName, payload);
        }
    }

    /// <summary>Tells every client the server is gone, and closes the port.</summary>
    [SuppressMessage(
        "Usage",
        "VSTHRD002:Avoid problematic synchronous waits",
        Justification = "The goodbyes leave on queues of their own that need nothing from this thread, and the wait is short."
    )]
    public void Dispose()
    {
        Task[] goodbyes;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            SendInfo(ClientMessage.RetireServer);
            foreach (Client client in _clients.Values)
            {
                client.Sender.Dispose();
            }

            goodbyes = [.. _clients.Values.Select(static client => client.Sender.Closed)];
            _clients.Clear();
        }

        _receiver.Dispose();
        ReportClients();
        _ = Task.WaitAll(goodbyes, _goodbyeTimeout);
    }

    private void OnMessage(uint type, NSObject? payload)
    {
        if (payload is not NSString name)
        {
            return;
        }

        string client = name;
        switch ((ServerMessage)type)
        {
            case ServerMessage.AddClientForInfo:
                Add(client, forFrames: false);
                break;
            case ServerMessage.AddClientForFrames:
                Add(client, forFrames: true);
                break;
            case ServerMessage.RemoveClientForInfo:
                Remove(client, forFrames: false);
                break;
            case ServerMessage.RemoveClientForFrames:
                Remove(client, forFrames: true);
                break;
            default:
                // A message of a later protocol: it asks for something this server does not have.
                break;
        }

        ReportClients();
    }

    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The sender goes with its client, which Remove, RemoveGoneClients or Dispose ends."
    )]
    private void Add(string name, bool forFrames)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            if (!_clients.TryGetValue(name, out Client? client))
            {
                var sender = MessageSender.TryCreate(name, RemoveGoneClients);
                if (sender is null)
                {
                    return;
                }

                client = new Client(sender);
                _clients.Add(name, client);
            }

            if (forFrames)
            {
                client.WantsFrames = true;
                if (_surfaceId != 0)
                {
                    // A surface that was published holds a frame.
                    client.Sender.Send((uint)ClientMessage.NewFrame);
                }
            }
            else
            {
                client.WantsInfo = true;
                if (_surfaceId != 0)
                {
                    using var id = NSNumber.FromUInt32(_surfaceId);
                    client.Sender.Send((uint)ClientMessage.UpdateSurfaceId, id);
                }
            }
        }
    }

    private void Remove(string name, bool forFrames)
    {
        lock (_gate)
        {
            if (!_clients.TryGetValue(name, out Client? client))
            {
                return;
            }

            client.WantsFrames &= !forFrames;
            client.WantsInfo &= forFrames;
            if (!client.WantsFrames && !client.WantsInfo)
            {
                _ = _clients.Remove(name);
                client.Sender.Dispose();
            }
        }
    }

    // A message found a client's port gone: the client ended without saying so.
    private void RemoveGoneClients()
    {
        lock (_gate)
        {
            foreach (
                (string name, Client client) in _clients
                    .Where(static c => c.Value.Sender.IsReceiverGone)
                    .ToArray()
            )
            {
                _ = _clients.Remove(name);
                client.Sender.Dispose();
            }
        }

        ReportClients();
    }

    private void ReportClients()
    {
        bool hasClients;
        lock (_gate)
        {
            hasClients = _clients.Values.Any(static client => client.WantsInfo);
            if (hasClients == _hasClients)
            {
                return;
            }

            _hasClients = hasClients;
        }

        _clientsChanged(hasClients);
    }

    // Called holding the lock.
    private void SendInfo(ClientMessage message, NSObject? payload = null)
    {
        foreach (Client client in _clients.Values)
        {
            if (client.WantsInfo)
            {
                client.Sender.Send((uint)message, payload);
            }
        }
    }

    private sealed class Client(MessageSender sender)
    {
        public MessageSender Sender { get; } = sender;

        public bool WantsInfo { get; set; }

        public bool WantsFrames { get; set; }
    }
}
