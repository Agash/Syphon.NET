using System.Diagnostics.CodeAnalysis;

namespace Syphon.NET.Tests;

/// <summary>What a client does with the frames it receives.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class ClientTests(TestContext context)
{
    [TestMethod]
    public async Task TryReceive_TellsNewFramesFromRepeats()
    {
        using SyphonServer server = new(Frames.UniqueName("repeat"));
        using SyphonClient client = new(server.Description);

        await PublishAsync(server, client, 1);
        Assert.AreEqual((1L, true), Receive(client));
        Assert.IsFalse(client.HasNewFrame);
        Assert.AreEqual((1L, false), Receive(client));

        await PublishAsync(server, client, 2);
        Assert.AreEqual((2L, true), Receive(client));
    }

    [TestMethod]
    public void TryReceive_BeforeTheFirstFrame_FindsNone()
    {
        using SyphonServer server = new(Frames.UniqueName("empty"));
        using SyphonClient client = new(server.Description);

        Assert.IsFalse(client.TryReceive(out _));
        Assert.IsFalse(client.HasNewFrame);
        Assert.IsTrue(client.IsServerRunning);
    }

    [TestMethod]
    public async Task TryReceive_WhileAFrameIsHeld_IsRefused()
    {
        using SyphonServer server = new(Frames.UniqueName("held"));
        using SyphonClient client = new(server.Description);
        await PublishAsync(server, client, 1);

        Assert.ThrowsExactly<InvalidOperationException>(() => ReceiveTwice(client));
    }

    [TestMethod]
    public async Task ObservedAt_IsTheClocksTime()
    {
        TimeProvider clock = TimeProvider.System;
        using SyphonServer server = new(Frames.UniqueName("clock"));
        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { TimeProvider = clock }
        );
        await PublishAsync(server, client, 1);

        TimeSpan before = clock.GetElapsedTime(0);
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            Assert.IsInRange(before, clock.GetElapsedTime(0), frame.ObservedAt);
        }
    }

    [TestMethod]
    public async Task AHeldFrame_StaysReadable_WhenTheServerChangesSizeAndStops()
    {
        SyphonServer server = new(Frames.UniqueName("kept surface"));
        using SyphonClient client = new(server.Description);
        await PublishAsync(server, client, 1);
        using ManualResetEventSlim replaced = new();

        // The frame is a ref struct, so the thread that holds it waits for the server to move on.
        Task<byte[]> reading = Task.Factory.StartNew(
            () =>
            {
                Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
                using (frame)
                {
                    replaced.Wait(context.CancellationToken);
                    return Frames.Read(in frame);
                }
            },
            context.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
        server.PublishPixels(Frames.Pattern(2, 128, 72), 128, 72);
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
        server.Dispose();
        await Waits.UntilAsync(() => !client.IsServerRunning, context.CancellationToken);
        replaced.Set();

        Assert.AreSequenceEqual(Frames.Pattern(1), await reading.Within(context.CancellationToken));
    }

    [TestMethod]
    public async Task ANewSize_ReachesTheClientAsOneFrame()
    {
        using SyphonServer server = new(Frames.UniqueName("resize"));
        using SyphonClient client = new(server.Description);
        await PublishAsync(server, client, 1);
        _ = Receive(client);

        server.PublishPixels(Frames.Pattern(2, 128, 72), 128, 72);
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);

        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            Assert.AreEqual(2, frame.Number);
            Assert.AreEqual(128, frame.Width);
            Assert.AreEqual(72, frame.Height);
            Assert.AreSequenceEqual(Frames.Pattern(2, 128, 72), Frames.Read(in frame));
        }
    }

    [TestMethod]
    public async Task CopyAsync_KeepsTheFrame_WhenTheServerMovesOn()
    {
        using var gpu = Gpu.OpenOrSkip();
        using SyphonServer server = new(Frames.UniqueName("copy"));
        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { Device = gpu.Device }
        );
        await PublishAsync(server, client, 1);

        SyphonFrameCopy copy = await Copy(client).Within(context.CancellationToken);
        await PublishAsync(server, client, 2);

        Assert.AreEqual(1, copy.Number);
        Assert.AreEqual(Frames.Width, copy.Width);
        Assert.AreEqual(Frames.Height, copy.Height);
        AssertHolds(copy, Frames.Pattern(1));
        copy.Dispose();
        copy.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => copy.Surface);
    }

    [TestMethod]
    public async Task CopyAsync_AcrossSizes_GivesEachCopyItsOwn()
    {
        using var gpu = Gpu.OpenOrSkip();
        using SyphonServer server = new(Frames.UniqueName("copy sizes"));
        using SyphonClient client = new(
            server.Description,
            new SyphonClientOptions { Device = gpu.Device }
        );
        uint number = 0;
        foreach (
            (int width, int height) in (ReadOnlySpan<(int, int)>)[(64, 48), (128, 72), (64, 48)]
        )
        {
            // Two at a time, so the second takes a surface while the first still has one.
            server.PublishPixels(Frames.Pattern(++number, width, height), width, height);
            await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
            using SyphonFrameCopy first = await Copy(client).Within(context.CancellationToken);
            using SyphonFrameCopy second = await Copy(client).Within(context.CancellationToken);

            Assert.AreNotEqual(first.Surface.SurfaceId, second.Surface.SurfaceId);
            AssertHolds(first, Frames.Pattern(number, width, height));
            AssertHolds(second, Frames.Pattern(number, width, height));
        }
    }

    [TestMethod]
    public async Task ACopy_OutlivesItsClient()
    {
        using var gpu = Gpu.OpenOrSkip();
        using SyphonServer server = new(Frames.UniqueName("copy outlives"));
        SyphonFrameCopy copy;
        using (
            SyphonClient client = new(
                server.Description,
                new SyphonClientOptions { Device = gpu.Device }
            )
        )
        {
            await PublishAsync(server, client, 5);
            copy = await Copy(client).Within(context.CancellationToken);
        }

        using (copy)
        {
            AssertHolds(copy, Frames.Pattern(5));
        }
    }

    [TestMethod]
    public async Task RunAsync_DeliversNewFramesOnce_UntilTheServerStops()
    {
        const uint Last = 10;
        SyphonServer server = new(Frames.UniqueName("run"));
        using SyphonClient client = new(server.Description);
        List<long> numbers = [];
        TaskCompletionSource last = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task run = client.RunAsync(
            (in frame) =>
            {
                Assert.IsTrue(frame.IsNew);
                numbers.Add(frame.Number);
                if (Frames.Index(Frames.Read(in frame)) == Last)
                {
                    last.TrySetResult();
                }
            },
            context.CancellationToken
        );
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            client.RunAsync(static (in _) => { }, context.CancellationToken)
        );

        for (uint i = 1; i <= Last; i++)
        {
            server.PublishPixels(Frames.Pattern(i), Frames.Width, Frames.Height);
            await Waits.SettledAsync(context.CancellationToken);
        }

        await last.Task.Within(context.CancellationToken);
        server.Dispose();
        await run.Within(context.CancellationToken);
        Assert.AreSequenceEqual(numbers.Distinct().Order(), numbers);
    }

    [TestMethod]
    public async Task RunAsync_EndsAsCancelled_AndCanStartAgain()
    {
        using SyphonServer server = new(Frames.UniqueName("cancel"));
        using SyphonClient client = new(server.Description);
        using CancellationTokenSource stop = new();
        Task first = client.RunAsync(static (in _) => { }, stop.Token);

        await stop.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            first.Within(context.CancellationToken)
        );

        Task second = client.RunAsync(static (in _) => { }, context.CancellationToken);
        client.Dispose();
        await second.Within(context.CancellationToken);
    }

    [TestMethod]
    public async Task RunAsync_FailsWithTheHandlersException()
    {
        using SyphonServer server = new(Frames.UniqueName("handler"));
        using SyphonClient client = new(server.Description);
        await PublishAsync(server, client, 1);

        await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            client
                .RunAsync(
                    static (in _) => throw new InvalidDataException("handler"),
                    context.CancellationToken
                )
                .Within(context.CancellationToken)
        );
        Assert.AreEqual((1L, false), Receive(client));
    }

    [TestMethod]
    public void ADisposedClient_RefusesUse()
    {
        using SyphonServer server = new(Frames.UniqueName("disposed client"));
        SyphonClient client = new(server.Description);
        client.Dispose();
        client.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => client.TryReceive(out _));
        Assert.IsFalse(client.HasNewFrame);
    }

    private static void ReceiveTwice(SyphonClient client)
    {
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            client.TryReceive(out _);
        }
    }

    private static (long Number, bool IsNew) Receive(SyphonClient client)
    {
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            return (frame.Number, frame.IsNew);
        }
    }

    [SuppressMessage(
        "Roslynator",
        "RCS1229",
        Justification = "The frame can go once the copy has begun."
    )]
    [SuppressMessage(
        "Usage",
        "MA0100",
        Justification = "The frame can go once the copy has begun."
    )]
    private static Task<SyphonFrameCopy> Copy(SyphonClient client)
    {
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            return frame.CopyAsync();
        }
    }

    private static void AssertHolds(SyphonFrameCopy copy, byte[] pixels)
    {
        byte[] kept = new byte[pixels.Length];
        Assert.AreEqual(kept.Length, copy.CopyPixelsTo(kept));
        Assert.AreSequenceEqual(pixels, kept);
    }

    private async Task PublishAsync(SyphonServer server, SyphonClient client, uint number)
    {
        server.PublishPixels(Frames.Pattern(number), Frames.Width, Frames.Height);
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
    }
}
