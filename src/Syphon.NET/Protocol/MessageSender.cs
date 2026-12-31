using System.Diagnostics.CodeAnalysis;
using CoreFoundation;

namespace Syphon.NET.Protocol;

/// <summary>
/// Sends to another side's message port, in order, on a queue of its own, so a slow receiver never blocks the caller.
/// While a message waits, a newer one of its type takes its place, as in the framework (SyphonMessageQueue.m): a receiver
/// that hangs costs one message per type, and gets the latest when it returns.
/// </summary>
[SuppressMessage(
    "Usage",
    "CA2213:Disposable fields should be disposed",
    Justification = "The port and its queue are disposed on the queue, once the last message is out."
)]
internal sealed class MessageSender : IDisposable
{
    // The framework's timeout; there is no reply to wait for.
    private const double SendTimeout = 60;

    private static readonly NSData _noPayload = new();

    private readonly Lock _gate = new();
    private readonly List<(uint Type, NSData Data)> _waiting = [];
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly CFMessagePort _port;
    private readonly DispatchQueue _queue;
    private readonly Action? _receiverGone;
    private bool _sending;
    private bool _closing;

    private MessageSender(CFMessagePort port, string name, Action? receiverGone)
    {
        _port = port;
        _queue = new DispatchQueue($"info.v002.syphon.send.{name}", concurrent: false);
        _receiverGone = receiverGone;
    }

    /// <summary>Gets completes when the messages sent before <see cref="Dispose"/> are out.</summary>
    public Task Closed => _closed.Task;

    /// <summary>Gets a value indicating whether the receiver's port is gone, found by a message that could not be sent.</summary>
    public bool IsReceiverGone { get; private set; }

    /// <summary>A sender to a port, or null when there is no port of that name.</summary>
    /// <param name="name">The port's name.</param>
    /// <param name="receiverGone">Called once, on the messaging queue, when the port turns out to be gone.</param>
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The sender has the port and disposes it."
    )]
    public static MessageSender? TryCreate(string name, Action? receiverGone = null) =>
        CFMessagePort.CreateRemotePort(allocator: null, name) is { } port
            ? new MessageSender(port, name, receiverGone)
            : null;

    public void Send(uint type, NSObject? payload = null)
    {
        NSData data = payload is null ? _noPayload : MessageArchive.Encode(payload);
        lock (_gate)
        {
            if (_closing || IsReceiverGone)
            {
                return;
            }

            _ = _waiting.RemoveAll(message => message.Type == type);
            _waiting.Add((type, data));
            Start();
        }
    }

    /// <summary>Closes the sender once the messages already sent are out, without waiting for them.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (!_closing)
            {
                _closing = true;
                Start();
            }
        }
    }

    // Called holding the lock.
    private void Start()
    {
        if (!_sending)
        {
            _sending = true;
            _queue.DispatchAsync(SendWaiting);
        }
    }

    private void SendWaiting()
    {
        while (TryTakeNext(out uint type, out NSData data))
        {
            // Without a reply mode there is no reply to wait for.
            CFMessagePortSendRequestStatus status = _port.SendRequest(
                (int)type,
                data,
                SendTimeout,
                0,
                replyMode: null,
                out _
            );
            if (status is CFMessagePortSendRequestStatus.IsInvalid)
            {
                lock (_gate)
                {
                    IsReceiverGone = true;
                    _waiting.Clear();
                }

                if (_receiverGone is not null)
                {
                    MessageReceiver.Post(_receiverGone);
                }
            }
        }
    }

    private bool TryTakeNext(out uint type, out NSData data)
    {
        lock (_gate)
        {
            if (_waiting is [var next, ..])
            {
                _waiting.RemoveAt(0);
                (type, data) = next;
                return true;
            }

            _sending = false;
            (type, data) = (0, _noPayload);
            if (!_closing)
            {
                return false;
            }
        }

        // Released and not invalidated: senders to the same name in one process share the port underneath.
        _port.Dispose();
        _queue.Dispose();
        _closed.SetResult();
        return false;
    }
}
