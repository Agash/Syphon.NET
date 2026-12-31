using System.Diagnostics.CodeAnalysis;
using Microsoft.Testing.Platform.Builder;

namespace Syphon.NET.Tests;

/// <summary>Runs the tests once the application has started, and ends it with their result.</summary>
[Register("TestRunnerDelegate")]
internal sealed class TestRunnerDelegate : NSApplicationDelegate
{
    public override void DidFinishLaunching(NSNotification notification) =>
        _ = Task.Run(RunTestsAsync);

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The run loop owns the process: a failure nobody reports here would leave the runner waiting."
    )]
    private static async Task RunTestsAsync()
    {
        try
        {
            // The first element is the program itself.
            string[] arguments = Environment.GetCommandLineArgs()[1..];
            ITestApplicationBuilder builder = await TestApplication
                .CreateBuilderAsync(arguments)
                .ConfigureAwait(false);
            builder.AddSelfRegisteredExtensions(arguments);
            using ITestApplication application = await builder.BuildAsync().ConfigureAwait(false);
            Environment.Exit(await application.RunAsync().ConfigureAwait(false));
        }
        catch (Exception error)
        {
            await Console
                .Error.WriteLineAsync($"The test run failed to start: {error}")
                .ConfigureAwait(false);
            Environment.Exit(1);
        }
    }
}
