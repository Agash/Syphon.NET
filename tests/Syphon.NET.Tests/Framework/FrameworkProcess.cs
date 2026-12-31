using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Syphon.NET.Tests.Framework;

/// <summary>A <see cref="FrameworkPeer"/> the tests started: this program, in a process of its own.</summary>
internal sealed class FrameworkProcess : IAsyncDisposable
{
    // macOS's number for the signal, which PosixSignal has no name for.
    private const PosixSignal Stop = (PosixSignal)17;

    private readonly Process _process;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly Task _reading;

    private FrameworkProcess(string mode, string name)
    {
        // ! A running program has a path.
        ProcessStartInfo start = new(Environment.ProcessPath!, [mode, name])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        // ! Null is for a document opened by the shell.
        _process = Process.Start(start)!;
        _reading = ReadAsync();
    }

    /// <summary>Starts a framework server that publishes <see cref="Frames.Pattern(uint, int, int)"/> frames.</summary>
    public static async Task<FrameworkProcess> ServeAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        FrameworkProcess server = new(FrameworkPeer.ServerMode, name);
        Assert.AreEqual(FrameworkPeer.Ready, await server.ReadLineAsync(cancellationToken));
        return server;
    }

    /// <summary>Starts a framework client that connects to the server of a name.</summary>
    public static async Task<FrameworkProcess> ReceiveAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        FrameworkProcess client = new(FrameworkPeer.ClientMode, name);
        Assert.AreEqual(FrameworkPeer.Ready, await client.ReadLineAsync(cancellationToken));
        return client;
    }

    /// <summary>The next line the peer writes.</summary>
    public async Task<string> ReadLineAsync(CancellationToken cancellationToken) =>
        await _lines.Reader.ReadAsync(cancellationToken).AsTask().Within(cancellationToken);

    /// <summary>Stops the process where it is, as a client that hangs.</summary>
    public void Suspend() => Assert.IsTrue(_process.Signal(Stop));

    public void Resume() => Assert.IsTrue(_process.Signal(PosixSignal.SIGCONT));

    public async ValueTask DisposeAsync()
    {
        _process.StandardInput.Close();
        try
        {
            await _process.WaitForExitAsync().Within(CancellationToken.None);
        }
        finally
        {
            _process.Kill();
            await _reading;
            _process.Dispose();
        }
    }

    private async Task ReadAsync()
    {
        while (await _process.StandardOutput.ReadLineAsync() is { } line)
        {
            _ = _lines.Writer.TryWrite(line);
        }

        _lines.Writer.Complete();
    }
}
