using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using ObjCRuntime;

namespace Syphon.NET.Tests.Framework;

/// <summary>
/// The Syphon framework in a process of its own, as a server or as a client. It is the implementation Syphon.NET is
/// checked against, so nothing here uses Syphon.NET.
/// </summary>
[SuppressMessage(
    "Globalization",
    "CA1303:Do not pass literals as localized parameters",
    Justification = "The lines are read by the tests."
)]
internal sealed class FrameworkPeer
{
    // SAFETY: the block and the function behind it live as long as the client that calls them, and it is called with
    // that client.
    public const string ServerMode = "--syphon-framework-server";
    public const string ClientMode = "--syphon-framework-client";
    public const string Ready = "READY";

    private static FrameworkObject? _client;

    private readonly string _mode;
    private readonly string _name;

    private FrameworkPeer(string mode, string name) => (_mode, _name) = (mode, name);

    /// <summary>The peer the arguments ask for, or null when they are the test platform's.</summary>
    public static FrameworkPeer? TryParse(string[] args) =>
        args is [ServerMode or ClientMode, var name] ? new FrameworkPeer(args[0], name) : null;

    /// <summary>Serves or receives until the standard input closes.</summary>
    public int Run()
    {
        using CancellationTokenSource stop = new();
        _ = Task.Run(async () =>
        {
            _ = await Console.In.ReadToEndAsync().ConfigureAwait(false);
            await stop.CancelAsync().ConfigureAwait(false);
        });
        if (_mode is ServerMode)
        {
            Serve(stop.Token);
        }
        else
        {
            Receive(stop.Token);
        }

        return 0;
    }

    // Called on the framework's queue for every frame.
    [UnmanagedCallersOnly]
    private static void OnFrame(nint block, nint client)
    {
        if (_client is not { } receiving)
        {
            return;
        }

        using IOSurface.IOSurface? surface = receiving.NewSurface();
        if (surface is null)
        {
            Console.WriteLine("FRAME gone");
            return;
        }

        byte[] pixels = Frames.Read(surface);
        uint frame = Frames.Index(pixels);
        bool exact = pixels
            .AsSpan()
            .SequenceEqual(Frames.Pattern(frame, (int)surface.Width, (int)surface.Height));
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"FRAME {frame} {surface.Width} {surface.Height} {(exact ? "exact" : "different")}"
            )
        );
    }

    // The framework hears of servers through the main thread's run loop.
    private static void Pump(double seconds) =>
        NSRunLoop.Current.RunUntil(NSRunLoopMode.Default, NSDate.FromTimeIntervalSinceNow(seconds));

    private void Serve(CancellationToken stop)
    {
        using NSString name = new(_name);
        FrameworkObject server = FrameworkObject
            .Class("SyphonServerBase")
            .New("initWithName:options:", name.Handle, 0);
        Console.WriteLine(Ready);
        for (uint frame = 1; !stop.IsCancellationRequested; frame++)
        {
            using (IOSurface.IOSurface surface = server.NewSurface(Frames.Width, Frames.Height))
            {
                Frames.Write(surface, Frames.Pattern(frame));
            }

            _ = server.Call("publish");
            Pump(0.016);
        }

        _ = server.Call("stop");
    }

    private void Receive(CancellationToken stop)
    {
        FrameworkObject directory = FrameworkObject
            .Class("SyphonServerDirectory")
            .Get("sharedDirectory");
        NSDictionary? description = null;
        while (description is null && !stop.IsCancellationRequested)
        {
            Pump(0.02);
            NSArray servers = directory.Get("servers").As<NSArray>();
            for (nuint i = 0; i < servers.Count; i++)
            {
                // ! The index is inside the list.
                NSDictionary server = servers.GetItem<NSDictionary>(i)!;
                if (
                    string.Equals(
                        server["SyphonServerDescriptionNameKey"]?.ToString(),
                        _name,
                        StringComparison.Ordinal
                    )
                )
                {
                    description = server;
                }
            }
        }

        if (description is null)
        {
            return;
        }

        unsafe
        {
            delegate* unmanaged<nint, nint, void> handler = &OnFrame;
            BlockLiteral onFrame = new(
                handler,
                description,
                typeof(FrameworkPeer),
                nameof(OnFrame)
            );
            _client = FrameworkObject
                .Class("SyphonClientBase")
                .New(
                    "initWithServerDescription:options:newFrameHandler:",
                    description.Handle,
                    0,
                    (nint)(&onFrame)
                );
        }

        Console.WriteLine(Ready);
        while (!stop.IsCancellationRequested && _client.Value.Call("isValid") is not 0)
        {
            Pump(0.02);
        }

        Console.WriteLine(_client.Value.Call("isValid") is 0 ? "RETIRED" : "STOPPED");
        _ = _client.Value.Call("stop");
    }
}
