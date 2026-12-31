using Syphon.NET.Protocol;

namespace Syphon.NET.Tests;

/// <summary>Clients and servers finding, losing and leaving each other.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class ConnectionTests(TestContext context)
{
    [TestMethod]
    public async Task AServer_KnowsWhetherItHasClients()
    {
        using SyphonServer server = new(Frames.UniqueName("clients"));
        System.Collections.Concurrent.ConcurrentQueue<bool> changes = new();
        server.ClientsChanged += (_, hasClients) => changes.Enqueue(hasClients);
        Assert.IsFalse(server.HasClients);

        // Both talk to one port, which the first to leave must not close for the other.
        SyphonClient first = new(server.Description);
        SyphonClient second = new(server.Description);
        await Waits.UntilAsync(() => server.HasClients, context.CancellationToken);
        first.Dispose();
        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);
        await Waits.UntilAsync(() => second.HasNewFrame, context.CancellationToken);
        Assert.IsTrue(server.HasClients);

        second.Dispose();
        await Waits.UntilAsync(() => changes.Count == 2, context.CancellationToken);
        Assert.IsFalse(server.HasClients);
        Assert.AreSequenceEqual([true, false], changes);
    }

    [TestMethod]
    public async Task ARename_ReachesTheClient()
    {
        using SyphonServer server = new(Frames.UniqueName("before"));
        using SyphonClient client = new(server.Description);
        await Waits.UntilAsync(() => server.HasClients, context.CancellationToken);

        string renamed = Frames.UniqueName("after");
        server.Name = renamed;

        Assert.AreEqual(renamed, server.Name);
        Assert.AreEqual(renamed, server.Description.Name);
        await Waits.UntilAsync(
            () => string.Equals(client.ServerName, renamed, StringComparison.Ordinal),
            context.CancellationToken
        );
    }

    [TestMethod]
    public async Task TheServersEnd_ReachesTheClient()
    {
        SyphonServer server = new(Frames.UniqueName("retire"));
        using SyphonClient client = new(server.Description);
        TaskCompletionSource retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ServerRetired += (_, _) => retired.SetResult();
        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);

        server.Dispose();

        await retired.Task.Within(context.CancellationToken);
        Assert.IsFalse(client.IsServerRunning);
        Assert.IsFalse(client.HasNewFrame);
        Assert.IsFalse(client.TryReceive(out _));
    }

    [TestMethod]
    [DataRow((uint)ClientMessage.NewFrame)]
    [DataRow((uint)ClientMessage.RetireServer)]
    public async Task AMessageAfterDispose_IsIgnored(uint message)
    {
        using SyphonServer server = new(Frames.UniqueName("late"));
        SyphonClient client = new(server.Description);
        bool retired = false;
        client.ServerRetired += (_, _) => retired = true;
        await Waits.UntilAsync(() => server.HasClients, context.CancellationToken);

        client.Dispose();
        client.Connection.OnMessage(message, payload: null);

        Assert.IsFalse(retired);
        Assert.IsFalse(client.HasNewFrame);
    }

    [TestMethod]
    public void APrivateServer_IsReachedThroughItsDescription()
    {
        using SyphonServer server = new(
            Frames.UniqueName("private"),
            new SyphonServerOptions { IsPrivate = true }
        );

        var read = SyphonServerDescription.FromPropertyList(server.Description.ToPropertyList());

        Assert.AreEqual(server.Description, read);
        Assert.IsTrue(read.SharesIOSurfaces);
        Assert.IsNotEmpty(read.ApplicationName);
        using SyphonClient client = new(read);
        Assert.IsTrue(client.IsServerRunning);
    }

    [TestMethod]
    public void FromPropertyList_OfSomethingElse_IsRefused()
    {
        Assert.IsFalse(SyphonServerDescription.TryFromPropertyList("not a property list"u8, out _));
        Assert.IsFalse(
            SyphonServerDescription.TryFromPropertyList("<plist><dict/></plist>"u8, out _)
        );
        Assert.ThrowsExactly<FormatException>(static () =>
            SyphonServerDescription.FromPropertyList([])
        );
    }

    [TestMethod]
    [DataRow("Studio", "Main", "Studio: Main")]
    [DataRow("Studio", "", "Studio")]
    [DataRow("", "Main", "Main")]
    public void ADescription_ReadsAsItsNames(string application, string name, string expected) =>
        Assert.AreEqual(
            expected,
            new SyphonServerDescription("id", name, application, sharesIOSurfaces: true).ToString()
        );
}
