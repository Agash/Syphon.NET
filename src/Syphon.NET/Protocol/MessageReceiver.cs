using CoreFoundation;

namespace Syphon.NET.Protocol;

/// <summary>
/// A local message port: every server and client owns one, named after its ID, and the other side sends to it by that
/// name. A message's number is its type and its data the archived payload (SyphonCFMessageReceiver.m). Every receiver of
/// the process shares one serial queue, as the framework's do.
/// </summary>
internal sealed class MessageReceiver : IDisposable
{
    private const string QueueLabel = "info.v002.syphon.messaging";

    private static readonly DispatchQueue _queue = new(QueueLabel, concurrent: false);

    private readonly CFMessagePort _port;

    // The port calls back into it for as long as it lives.
    private readonly CFMessagePort.CFMessagePortCallBack _callback;

    /// <summary>Initializes a new instance of the <see cref="MessageReceiver"/> class and opens its port.</summary>
    /// <param name="name">The port's name, the ID of the server or client.</param>
    /// <param name="handler">Takes each message's type and payload on the messaging queue; it does not throw.</param>
    public MessageReceiver(string name, Action<uint, NSObject?> handler)
    {
        _callback = (type, data) =>
        {
            handler((uint)type, MessageArchive.Decode(data));

            // ! No message has a reply, and the port takes null for none.
            return null!;
        };
        _port = CFMessagePort.CreateLocalPort(name, _callback, allocator: null)
            ?? throw new SyphonException($"The message port {name} could not be opened.");
        _port.SetDispatchQueue(_queue);
    }

    /// <summary>Runs work between two messages, on the messaging queue.</summary>
    public static void Post(Action work) => _queue.DispatchAsync(work);

    /// <summary>
    /// Closes the port. No message is being handled when this returns and none follows, except for the one whose handler
    /// is the caller.
    /// </summary>
    public void Dispose()
    {
        if (string.Equals(DispatchQueue.CurrentQueueLabel, QueueLabel, StringComparison.Ordinal))
        {
            _port.Invalidate();
        }
        else
        {
            _queue.DispatchSync(_port.Invalidate);
        }

        _port.Dispose();
        GC.KeepAlive(_callback);
    }
}
