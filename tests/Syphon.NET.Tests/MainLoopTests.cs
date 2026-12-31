namespace Syphon.NET.Tests;

/// <summary>
/// The guards of <see cref="SyphonMainLoop"/>. The test host's main thread belongs to AppKit, so serving it is covered by
/// the smoke sample, a console program.
/// </summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class MainLoopTests
{
    [TestMethod]
    public void Run_OffTheMainThread_IsRefused()
    {
        Assert.ThrowsExactly<InvalidOperationException>(static () =>
            SyphonMainLoop.Run(static () => Task.FromResult(0))
        );
        Assert.ThrowsExactly<InvalidOperationException>(static () =>
            SyphonMainLoop.Run(static () => Task.CompletedTask)
        );
    }
}
