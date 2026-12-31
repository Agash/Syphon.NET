using System.Globalization;
using Syphon.NET.Tests.Framework;

namespace Syphon.NET.Tests;

/// <summary>
/// Syphon.NET and the Syphon framework in two processes: each finds the other through its own directory, and frames cross
/// byte-exact in both directions.
/// </summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class InteropTests(TestContext context)
{
    private const string Retired = "RETIRED";

    [TestMethod]
    public async Task FrameworkServer_IsFound_ReceivedByteExact_AndLeaves()
    {
        string name = Frames.UniqueName("from framework");
        using SyphonServerDirectory directory = new();
        SyphonServerDescription server;
        await using (await FrameworkProcess.ServeAsync(name, context.CancellationToken))
        {
            server = await directory
                .WaitForServerAsync(
                    s => string.Equals(s.Name, name, StringComparison.Ordinal),
                    context.CancellationToken
                )
                .Within(context.CancellationToken);
            Assert.IsTrue(server.SharesIOSurfaces);
            using SyphonClient client = new(server);

            // The server writes every frame into one surface, so a frame can already show the next one: numbers never
            // go back, but one can be seen twice.
            List<uint> frames = [];
            while (frames.Count < 5)
            {
                await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
                frames.Add(ReceivePattern(client));
            }

            Assert.AreSequenceEqual(frames.Order(), frames);
            Assert.IsGreaterThan(frames[0], frames[^1]);
        }

        await Waits.UntilAsync(
            () => !directory.Servers.Contains(server),
            context.CancellationToken
        );
    }

    [TestMethod]
    public async Task Server_IsReceivedByTheFrameworkByteExact_AcrossSizes_UntilItStops()
    {
        SyphonServer server = new(Frames.UniqueName("to framework"));
        await using FrameworkProcess client = await FrameworkProcess.ReceiveAsync(
            server.Name,
            context.CancellationToken
        );
        await Waits.UntilAsync(() => server.HasClients, context.CancellationToken);

        uint number = 0;
        foreach (
            (int width, int height) in (ReadOnlySpan<(int, int)>)[(64, 48), (128, 72), (64, 48)]
        )
        {
            server.PublishPixels(Frames.Pattern(++number, width, height), width, height);
            Assert.AreEqual(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"FRAME {number} {width} {height} exact"
                ),
                await client.ReadLineAsync(context.CancellationToken)
            );
        }

        server.Dispose();
        Assert.AreEqual(Retired, await client.ReadLineAsync(context.CancellationToken));
    }

    [TestMethod]
    public async Task AClientThatHangs_DoesNotHoldUpTheServer_AndMissesFramesForNewerOnes()
    {
        const int Published = 200;
        SyphonServer server = new(Frames.UniqueName("hang"));
        await using FrameworkProcess client = await FrameworkProcess.ReceiveAsync(
            server.Name,
            context.CancellationToken
        );
        await Waits.UntilAsync(() => server.HasClients, context.CancellationToken);

        client.Suspend();
        long start = TimeProvider.System.GetTimestamp();
        for (uint i = 1; i <= Published; i++)
        {
            server.PublishPixels(Frames.Pattern(i), Frames.Width, Frames.Height);
        }

        server.Dispose();
        TimeSpan elapsed = TimeProvider.System.GetElapsedTime(start);
        client.Resume();

        Assert.IsLessThan(TimeSpan.FromSeconds(5), elapsed);
        int frames = 0;
        while (await client.ReadLineAsync(context.CancellationToken) is not Retired)
        {
            frames++;
        }

        Assert.IsInRange(1, Published / 2, frames);
    }

    private static uint ReceivePattern(SyphonClient client)
    {
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            byte[] pixels = Frames.Read(in frame);
            uint number = Frames.Index(pixels);
            Assert.AreSequenceEqual(
                Frames.Pattern(number),
                pixels,
                $"Frame {number} is not whole."
            );
            return number;
        }
    }
}
