# Syphon.NET

[![NuGet](https://img.shields.io/nuget/v/Syphon.NET.svg)](https://www.nuget.org/packages/Syphon.NET)
[![build](https://github.com/Agash/Syphon.NET/actions/workflows/build.yml/badge.svg)](https://github.com/Agash/Syphon.NET/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

[Syphon](https://syphon.info) for .NET 11: share video frames between macOS applications in real time
as IOSurfaces. Frames published here appear in OBS, Resolume, MadMapper, TouchDesigner and every other
Syphon application, and theirs can be received here.

It implements the Syphon protocol: server announcements and the server directory over distributed
notifications, the per-server and per-client message ports, and global IOSurfaces for frames, on
Microsoft's macOS bindings (Foundation, CoreFoundation, IOSurface, Metal). It is tested byte-exact in
both directions against the Syphon framework running in a separate process.

- Native AOT compatible, with no native dependencies.
- A received frame is the server's own surface, so receiving costs no copy.
- Zero-copy publishing: render straight into the server's surface.
- Frames and messages never wait for the main thread; only finding servers uses its run loop.
- A client that hangs costs a server one waiting message of each kind.

## Requirements

- macOS 15 or later, with a Metal GPU.
- .NET 11 with the `macos` workload (the library targets `net11.0-macos`).

## Install

```sh
dotnet add package Syphon.NET
```

## Publish

```csharp
using SyphonServer server = new("My Output");

// Copy a Metal texture into the server's surface on the GPU, as part of your command buffer:
server.PublishTexture(texture, commandBuffer);

// A part of it, from a renderer that leaves rows bottom first:
server.PublishTexture(texture, commandBuffer, new MTLRegion(new(0, 0, 0), new(1280, 720, 1)), flipped: true);

// Or render into the server's surface directly, with no copy:
using (SyphonServerFrame frame = server.BeginFrame(1920, 1080))
{
    Render(frame.CreateTexture(device)); // or write frame.Surface on the CPU
    frame.Publish();
}

// Or from CPU memory (BGRA rows):
server.PublishPixels(bgraPixels, width: 1920, height: 1080);
```

Syphon has no lock on its surface, so a frame must be whole before clients are told of it. `frame.Publish()`
announces it at once, for work that has already finished; `frame.Publish(rendered, value)` announces it
when your rendering work signals an `MTLSharedEvent` to that value, without the CPU waiting for the GPU,
as Syphon's own Metal server does from a command buffer's completion:

```csharp
using (SyphonServerFrame frame = server.BeginFrame(1920, 1080))
{
    Render(frame.CreateTexture(device), commandBuffer);
    commandBuffer.EncodeSignal(rendered, ++value);
    frame.Publish(rendered, value);
    commandBuffer.Commit();
}
```

Frames are 8-bit BGRA, as every Syphon server's are. The server is announced when it is created and
retired when it is disposed (or the process exits). `HasClients` and `ClientsChanged` tell whether
anyone is watching; setting `Name` renames it for everyone. In OBS, add a **Syphon Client** source and
choose "My Output".

Frames are top row first, as Metal lays out a texture and as the Syphon framework's Metal server
publishes them; the framework's OpenGL server writes them bottom row first, and Syphon carries no
orientation to tell the two apart. OBS samples every Syphon surface as OpenGL's, so it shows Metal servers
(this one, and the framework's own) upside down; turn the source upright in OBS with
**Transform, Flip Vertical**.

The options of servers, clients and directories take an `ILoggerFactory`. Servers log starting, renames,
surface changes and stopping; clients log connecting and losing their server; directories log servers
coming and going. An exception from one of your event handlers is logged too and stops nothing else.

## Find servers

```csharp
using SyphonServerDirectory directory = new();

foreach (SyphonServerDescription s in directory.Servers)
    Console.WriteLine($"{s.Name} ({s.ApplicationName})");

SyphonServerDescription obs = await directory.WaitForServerAsync(s => s.ApplicationName == "OBS", cancellationToken);

await foreach (var servers in directory.WatchAsync(cancellationToken))
    Show(servers); // each time a server starts, stops or is renamed
```

`ServerAnnounced`, `ServerUpdated` and `ServerRetired` report the same changes as events, on the main
thread. A server made with `IsPrivate` stays out of directories; hand its `Description.ToPropertyList()`
to the client, which reads it back with `SyphonServerDescription.FromPropertyList`.

## Console hosts

macOS delivers the notifications Syphon finds servers with only through the main thread's run loop.
An AppKit or MAUI application serves it already. A console or server host hands its main thread to
`SyphonMainLoop`, which runs the host's work on the thread pool meanwhile:

```csharp
return SyphonMainLoop.Run(async () =>
{
    using SyphonServerDirectory directory = new();
    SyphonServerDescription obs = await directory.WaitForServerAsync(s => s.ApplicationName == "OBS");
    // ...
    return 0;
});
```

Without it, a directory sees no servers, and a server is found only by directories that were already
running when it started. Frames and client connections need no run loop.

## Receive

`SyphonFrame` is the server's surface, valid until disposed. Read it (`CopyPixelsTo`), use it on the GPU
(`CreateTexture`), or keep a copy (`CopyAsync`):

```csharp
using SyphonClient client = new(obs);

await client.RunAsync((in SyphonFrame frame) =>
{
    IMTLTexture texture = frame.CreateTexture(device); // the server's surface, no copy
    Console.WriteLine($"#{frame.Number} {frame.Width}x{frame.Height}");
}, cancellationToken);
```

Frames are the server's surface as it wrote it, as the Syphon framework's Metal client hands them on:
top row first from a Metal server, bottom row first from an OpenGL one. Syphon carries no orientation, so
a receiver that shows OpenGL servers upright flips them itself, by choice per server.

`RunAsync` delivers each new frame as the server announces it, on the thread pool, and completes when
the server stops. For a loop of your own, `TryReceive` takes the current frame:

```csharp
if (client.HasNewFrame && client.TryReceive(out SyphonFrame frame))
{
    Task<SyphonFrameCopy> copying;
    using (frame)
    {
        copying = frame.CopyAsync(); // on the GPU, into a surface of the client's own
    }

    using SyphonFrameCopy copy = await copying;
}
```

A frame is new once the server announces it complete. A server writes every frame into the same
surface, so a frame read while the server writes the next one can already show it, as in every Syphon
client. `frame.Surface` is Microsoft's `IOSurface` binding, ready for VideoToolbox or Core Image.

## Coming from the Syphon framework

| Syphon framework | Syphon.NET |
| --- | --- |
| `SyphonMetalServer initWithName:device:options:` | `new SyphonServer(name, options)` |
| `publishFrameTexture:onCommandBuffer:imageRegion:flipped:` | `PublishTexture` |
| `newFrameImage` on the server's side (rendering into the surface) | `BeginFrame`, `SyphonServerFrame.Publish` |
| `hasClients`, `serverDescription`, `stop` | `HasClients`, `Description`, `Dispose` |
| `SyphonServerDirectory sharedDirectory`, `servers` | `new SyphonServerDirectory()`, `Servers` |
| `SyphonServerAnnounceNotification` and friends | `ServerAnnounced`, `ServerUpdated`, `ServerRetired` |
| `SyphonMetalClient initWithServerDescription:device:options:newFrameHandler:` | `new SyphonClient(description)`, `RunAsync` |
| `newFrameImage`, `hasNewFrame`, `isValid` | `TryReceive`, `HasNewFrame`, `IsServerRunning` |
| `SyphonServerOptionIsPrivate` | `SyphonServerOptions.IsPrivate` |

## Building from source

```sh
git clone --recursive https://github.com/Agash/Syphon.NET
cd Syphon.NET
dotnet build Syphon.NET.slnx
dotnet test --solution Syphon.NET.slnx
```

The interop tests build the Syphon framework in `external/Syphon-Framework`, which is also the protocol
reference; nothing from it ships. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
