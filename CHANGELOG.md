# Changelog

## Unreleased

### What to change

| Before | Now |
| --- | --- |
| `description.Uuid`, `AppName` | `Id`, `ApplicationName` |
| `client.TryReceive(out frame) == SyphonReceiveResult.Received` | `client.TryReceive(out frame)`; `client.IsServerRunning` tells a stopped server from one without a frame |
| `client.IsValid` | `client.IsServerRunning` |
| Descriptions are equal when their `Uuid` is | Equal when all their values are; compare `Id` to follow a server through a rename |
| `frame.FrameNumber`, `ObservedAtNanoseconds` | `Number`, `ObservedAt` (a `TimeSpan` on the options' `TimeProvider`) |
| `frame.Retain()`, `SyphonFrameLease` | `await frame.CopyAsync()`, `SyphonFrameCopy` |
| `new SyphonServerDirectory(loggerFactory, timeProvider)` | `new SyphonServerDirectory(new SyphonServerDirectoryOptions { ... })` |
| `server.Surface` | `BeginFrame(...)`, whose frame has it |

`RunAsync` calls its handler on the thread pool, fails with the handler's exception and ends as cancelled
when its token is; it completes normally when the server stops.

### Fixed

- A frame that is held stays readable when its server changes size or stops.
- A client that hangs no longer keeps every message and holds up the server for a minute when it stops: a
  newer message replaces one of its kind that waits, and stopping waits one second at most.
- Two clients of one server in the same process no longer cut each other off when one leaves.
- `HasNewFrame` is false once the server stopped.
- A new frame size reaches a client as one frame.
- A frame the GPU finishes after one of a newer size is out is dropped.
- Keeping a copy does not block, and leaks nothing when the size changes.
- Exceptions from event handlers are logged and stop nothing.
- `SyphonMainLoop` sleeps until there is something to do.

### Changed

- C# 15's memory safety rules are on: every unsafe operation is marked where it happens.
- The interop tests build the Syphon framework from its sources; Python is not needed any more.
