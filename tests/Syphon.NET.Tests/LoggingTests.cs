namespace Syphon.NET.Tests;

/// <summary>What an operator reads of servers, clients and directories: their lifecycle, and every failure.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class LoggingTests(TestContext context) : IDisposable
{
    private readonly CapturingLoggerFactory _logs = new();

    public void Dispose() => _logs.Dispose();

    [TestMethod]
    public async Task ServerClientAndDirectory_LogTheirLifecycle()
    {
        string name = Frames.UniqueName("logging");
        using SyphonServerDirectory directory = new(
            new SyphonServerDirectoryOptions { LoggerFactory = _logs }
        );
        SyphonServer server = new(name, new SyphonServerOptions { LoggerFactory = _logs });
        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { LoggerFactory = _logs }
        );
        await Waits.UntilAsync(
            () => server.HasClients && _logs.Has(90, name),
            context.CancellationToken
        );
        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);
        server.PublishPixels(Frames.Pattern(2), Frames.Width, Frames.Height);
        server.Dispose();
        await Waits.UntilAsync(
            () => _logs.Has(72, name) && _logs.Has(92, name),
            context.CancellationToken
        );

        Assert.Contains(name, _logs.Single(50).Message);
        Assert.Contains(name, _logs.Single(51).Message);
        Assert.Contains("2 frames", _logs.Single(54).Message);
        Assert.Contains(name, _logs.Single(70).Message);
        Assert.DoesNotContain(static entry => entry.Level >= LogLevel.Warning, _logs.Entries);
    }

    [TestMethod]
    public void AClientOfAServerThatIsNotRunning_LogsIt()
    {
        SyphonServer server = new(Frames.UniqueName("gone"));
        server.Dispose();

        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { LoggerFactory = _logs }
        );

        Assert.IsFalse(client.IsServerRunning);
        Assert.AreEqual(LogLevel.Warning, _logs.Single(71).Level);
    }

    [TestMethod]
    public async Task AHandlerThatThrows_IsLogged_AndStopsNothing()
    {
        string name = Frames.UniqueName("handlers");
        using SyphonServerDirectory directory = new(
            new SyphonServerDirectoryOptions { LoggerFactory = _logs }
        );
        directory.ServerAnnounced += static (_, _) => throw new InvalidDataException("directory");
        SyphonServer server = new(name, new SyphonServerOptions { LoggerFactory = _logs });
        server.ClientsChanged += static (_, _) => throw new InvalidDataException("server");
        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { LoggerFactory = _logs }
        );
        client.ServerRetired += static (_, _) => throw new InvalidDataException("client");

        await Waits.UntilAsync(
            () => _logs.Has(56, name) && _logs.Has(95, name),
            context.CancellationToken
        );
        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
        server.Dispose();
        await Waits.UntilAsync(() => _logs.Has(74, name), context.CancellationToken);

        Assert.IsInstanceOfType<InvalidDataException>(_logs.Single(74).Exception);
        Assert.IsInstanceOfType<InvalidDataException>(_logs.Single(95, name).Exception);
    }
}
