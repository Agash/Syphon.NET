using Syphon.NET.Protocol;

namespace Syphon.NET.Tests;

/// <summary>A server whose application ended without a word is dropped when it does not answer.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class SilentServerTests(TestContext context)
{
    [TestMethod]
    public async Task AServerThatDoesNotAnswer_IsDropped_AndOneThatDoesStays()
    {
        ManualTimer clock = new();
        CapturingLoggerFactory logs = new();
        using SyphonServerDirectory directory = new(
            new SyphonServerDirectoryOptions { LoggerFactory = logs, TimeProvider = clock }
        );
        using SyphonServer alive = new(Frames.UniqueName("alive"));
        SyphonServerDescription silent = new(
            SyphonProtocol.CreateId(),
            Frames.UniqueName("silent"),
            "Gone",
            sharesIOSurfaces: true
        );
        using (NSDictionary announcement = ServerDescriptionDictionary.Create(silent))
        {
            NotificationHub.Post(SyphonProtocol.Announce, silent.Id, announcement);
        }

        await Waits.UntilAsync(
            () =>
                directory.Servers.Contains(silent) && directory.Servers.Contains(alive.Description),
            context.CancellationToken
        );

        // The announcement answered the request the directory started with; the next one gets none.
        await Waits.UntilAsync(() => clock.IsRunning, context.CancellationToken);
        clock.Fire();
        directory.Refresh();
        await Waits.UntilAsync(() => clock.IsRunning, context.CancellationToken);
        await AnswersAsync(alive);
        clock.Fire();

        await Waits.UntilAsync(
            () => !directory.Servers.Contains(silent),
            context.CancellationToken
        );
        Assert.Contains(alive.Description, directory.Servers);
        Assert.AreEqual(LogLevel.Information, logs.Single(93, silent.Name).Level);
    }

    // A directory of its own hears the server's answer after the one under test did: notifications arrive in order.
    private async Task AnswersAsync(SyphonServer server)
    {
        using SyphonServerDirectory witness = new();
        await witness
            .WaitForServerAsync(
                s => string.Equals(s.Id, server.Description.Id, StringComparison.Ordinal),
                context.CancellationToken
            )
            .Within(context.CancellationToken);
    }
}
