using System.Collections.Concurrent;
using Syphon.NET.Protocol;

namespace Syphon.NET.Tests;

/// <summary>The message ports under servers and clients.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class MessagingTests(TestContext context)
{
    [TestMethod]
    public async Task Messages_SentBeforeDispose_ArriveInOrder()
    {
        ConcurrentQueue<(uint Type, string? Text)> received = new();
        string name = SyphonProtocol.CreateId();
        using MessageReceiver receiver = new(name, (type, payload) =>
            received.Enqueue((type, payload?.ToString()))
        );
        // ! The receiver above has the port.
        using MessageSender sender = MessageSender.TryCreate(name)!;
        using NSString first = new("first");
        using NSString last = new("last");

        sender.Send(7, first);
        sender.Send(8);
        sender.Send(9, last);
        sender.Dispose();
        await sender.Closed.Within(context.CancellationToken);

        await Waits.UntilAsync(() => received.Count == 3, context.CancellationToken);
        Assert.AreSequenceEqual([(7u, "first"), (8u, null), (9u, "last")], received);
    }

    [TestMethod]
    public async Task ASenderWhoseReceiverIsGone_SaysSoOnce()
    {
        string name = SyphonProtocol.CreateId();
        MessageReceiver receiver = new(name, static (_, _) => { });
        int gone = 0;
        // ! The receiver above has the port.
        using MessageSender sender = MessageSender.TryCreate(name, () => gone++)!;
        receiver.Dispose();

        sender.Send(1);
        await Waits.UntilAsync(() => sender.IsReceiverGone, context.CancellationToken);
        sender.Send(1);

        await Waits.SettledAsync(context.CancellationToken);
        Assert.AreEqual(1, gone);
        Assert.IsNull(MessageSender.TryCreate(name));
    }
}
