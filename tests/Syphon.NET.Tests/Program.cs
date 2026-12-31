using Syphon.NET.Tests.Framework;

namespace Syphon.NET.Tests;

/// <summary>
/// The test host. Servers and directories are found through the main thread's run loop, so the tests run inside an AppKit
/// application, which the SDK's own entry point does not start. Started with the peer's arguments, the same program is
/// the Syphon framework's side of the interop tests.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        NSApplication.Init();
        if (FrameworkPeer.TryParse(args) is { } peer)
        {
            return peer.Run();
        }

        using TestRunnerDelegate runner = new();
        NSApplication application = NSApplication.SharedApplication;
        application.Delegate = runner;
        application.Run();

        // Run does not return: the delegate ends the process with the tests' result.
        return 0;
    }
}
