namespace Syphon.NET.Tests;

/// <summary>Every way a server publishes a frame, as a client sees it.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class ServerTests(TestContext context)
{
    [TestMethod]
    public async Task PublishPixels_ReachesTheClientByteExact()
    {
        using SyphonServer server = new(Frames.UniqueName("pixels"));
        using SyphonClient client = new(server.Description);

        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);

        await ExpectAsync(client, Frames.Pattern(1));
    }

    [TestMethod]
    public async Task PublishPixels_WithAStride_LeavesTheGapsOut()
    {
        const int Stride = (Frames.Width * 4) + 20;
        byte[] pixels = Frames.Pattern(3);
        byte[] padded = new byte[(Stride * (Frames.Height - 1)) + (Frames.Width * 4)];
        for (int y = 0; y < Frames.Height; y++)
        {
            pixels.AsSpan(y * Frames.Width * 4, Frames.Width * 4).CopyTo(padded.AsSpan(y * Stride));
        }

        using SyphonServer server = new(Frames.UniqueName("stride"));
        using SyphonClient client = new(server.Description);

        server.PublishPixels(padded, Frames.Width, Frames.Height, Stride);

        await ExpectAsync(client, pixels);
    }

    [TestMethod]
    public void PublishPixels_ThatDoNotFit_AreRefused()
    {
        using SyphonServer server = new(Frames.UniqueName("refused"));

        Assert.ThrowsExactly<ArgumentException>(() => server.PublishPixels(new byte[15], 2, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            server.PublishPixels(new byte[16], 2, 2, stride: 7)
        );
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            server.PublishPixels(new byte[16], 0, 2)
        );
    }

    [TestMethod]
    public async Task BeginFrame_RendersIntoTheSurfaceClientsRead()
    {
        using SyphonServer server = new(Frames.UniqueName("zero copy"));
        using SyphonClient client = new(server.Description);

        using (SyphonServerFrame frame = server.BeginFrame(Frames.Width, Frames.Height))
        {
            Assert.AreEqual(Frames.Width, frame.Width);
            Assert.AreEqual(Frames.Height, frame.Height);
            Frames.Write(frame.Surface, Frames.Pattern(9));
            frame.Publish();
        }

        await ExpectAsync(client, Frames.Pattern(9));
    }

    [TestMethod]
    public async Task BeginFrame_ThatIsNotPublished_ReachesNobody()
    {
        using SyphonServer server = new(Frames.UniqueName("given up"));
        using SyphonClient client = new(server.Description);
        server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height);
        await ExpectAsync(client, Frames.Pattern(1));

        server.BeginFrame(Frames.Width, Frames.Height).Dispose();

        await Waits.SettledAsync(context.CancellationToken);
        Assert.IsFalse(client.HasNewFrame);
    }

    [TestMethod]
    public void BeginFrame_WhileOneIsOpen_IsRefused()
    {
        using SyphonServer server = new(Frames.UniqueName("open"));
        using SyphonServerFrame open = server.BeginFrame(Frames.Width, Frames.Height);

        Assert.ThrowsExactly<InvalidOperationException>(() =>
            server.BeginFrame(Frames.Width, Frames.Height)
        );
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            server.PublishPixels(Frames.Pattern(1), Frames.Width, Frames.Height)
        );
    }

    [TestMethod]
    public void Publish_OfAFrameThatEnded_IsRefused()
    {
        using SyphonServer server = new(Frames.UniqueName("twice"));

        Assert.ThrowsExactly<InvalidOperationException>(() => PublishTwice(server));
    }

    [TestMethod]
    public async Task Publish_OnASharedEvent_ReachesClientsOnceItIsSignalled()
    {
        using var gpu = Gpu.OpenOrSkip();
        // ! Metal gives none only when it runs out of memory.
        using IMTLSharedEvent rendered = gpu.Device.CreateSharedEvent()!;
        using SyphonServer server = new(Frames.UniqueName("event"));
        using SyphonClient client = new(server.Description);

        using (SyphonServerFrame frame = server.BeginFrame(Frames.Width, Frames.Height))
        {
            Frames.Write(frame.Surface, Frames.Pattern(6));
            frame.Publish(rendered, 1);
        }

        await Waits.SettledAsync(context.CancellationToken);
        Assert.IsFalse(client.HasNewFrame, "The frame was published before it was rendered.");
        rendered.SignaledValue = 1;
        await ExpectAsync(client, Frames.Pattern(6));
    }

    [TestMethod]
    public async Task PublishTexture_CopiesTheTextureOnTheGpu()
    {
        using var gpu = Gpu.OpenOrSkip();
        using IMTLTexture texture = gpu.CreateTexture(Frames.Pattern(4));
        using SyphonServer server = new(Frames.UniqueName("texture"));
        using SyphonClient client = new(server.Description);

        // ! Metal gives none only when it runs out of memory.
        using IMTLCommandBuffer commands = gpu.Queue.CommandBuffer()!;
        server.PublishTexture(texture, commands);
        commands.Commit();

        await ExpectAsync(client, Frames.Pattern(4));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PublishTexture_OfARegion_PublishesIt_TurnedOverWhenAsked(bool flipped)
    {
        const int Outer = 96;
        const int Left = 8;
        const int Top = 16;
        byte[] whole = Frames.Pattern(6, Outer, Outer);
        byte[] expected = new byte[Frames.Width * Frames.Height * 4];
        for (int y = 0; y < Frames.Height; y++)
        {
            int from = Top + (flipped ? Frames.Height - 1 - y : y);
            whole
                .AsSpan(((from * Outer) + Left) * 4, Frames.Width * 4)
                .CopyTo(expected.AsSpan(y * Frames.Width * 4));
        }

        using var gpu = Gpu.OpenOrSkip();
        using IMTLTexture texture = gpu.CreateTexture(whole, Outer, Outer);
        using SyphonServer server = new(Frames.UniqueName("region"));
        using SyphonClient client = new(server.Description);

        // ! Metal gives none only when it runs out of memory.
        using IMTLCommandBuffer commands = gpu.Queue.CommandBuffer()!;
        MTLRegion region = new(
            new MTLOrigin(Left, Top, 0),
            new MTLSize(Frames.Width, Frames.Height, 1)
        );
        server.PublishTexture(texture, commands, region, flipped);
        commands.Commit();

        await ExpectAsync(client, expected);
    }

    [TestMethod]
    public void PublishTexture_ThatIsNoSyphonFrame_IsRefused()
    {
        using var gpu = Gpu.OpenOrSkip();
        using SyphonServer server = new(Frames.UniqueName("no frame"));
        using IMTLTexture rgba = gpu.CreateTexture(
            Frames.Width,
            Frames.Height,
            MTLPixelFormat.RGBA8Unorm
        );
        using IMTLTexture bgra = gpu.CreateTexture(Frames.Width, Frames.Height);
        // ! Metal gives none only when it runs out of memory.
        using IMTLCommandBuffer commands = gpu.Queue.CommandBuffer()!;
        MTLRegion outside = new(
            new MTLOrigin(1, 0, 0),
            new MTLSize(Frames.Width, Frames.Height, 1)
        );

        Assert.ThrowsExactly<ArgumentException>(() => server.PublishTexture(rgba, commands));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            server.PublishTexture(bgra, commands, outside)
        );
    }

    [TestMethod]
    public async Task AFrameOverrunByANewSize_IsDropped()
    {
        using var gpu = Gpu.OpenOrSkip();
        // ! Metal gives none only when it runs out of memory.
        using IMTLSharedEvent gate = gpu.Device.CreateSharedEvent()!;
        using IMTLTexture texture = gpu.CreateTexture(Frames.Pattern(1));
        using SyphonServer server = new(Frames.UniqueName("overrun"));
        using SyphonClient client = new(server.Description);

        // The GPU holds the first frame back until the second one, of another size, is out.
        // ! Metal gives none only when it runs out of memory.
        using IMTLCommandBuffer commands = gpu.Queue.CommandBuffer()!;
        commands.EncodeWait(gate, 1);
        server.PublishTexture(texture, commands);
        commands.Commit();
        server.PublishPixels(Frames.Pattern(2, 128, 72), 128, 72);
        await ExpectAsync(client, Frames.Pattern(2, 128, 72));

        gate.SignaledValue = 1;
        commands.WaitUntilCompleted();
        server.PublishPixels(Frames.Pattern(3, 128, 72), 128, 72);

        await ExpectAsync(client, Frames.Pattern(3, 128, 72));
        Assert.IsTrue(client.TryReceive(out SyphonFrame last));
        using (last)
        {
            Assert.AreEqual(2, last.Number);
        }
    }

    [TestMethod]
    public void ADisposedServer_RefusesUse()
    {
        SyphonServer server = new(Frames.UniqueName("disposed"));
        server.Dispose();
        server.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() =>
            server.PublishPixels(new byte[4], 1, 1)
        );
        Assert.ThrowsExactly<ObjectDisposedException>(() => server.BeginFrame(1, 1));
        Assert.ThrowsExactly<ObjectDisposedException>(() => server.Name = "other");
    }

    private static void PublishTwice(SyphonServer server)
    {
        using SyphonServerFrame frame = server.BeginFrame(Frames.Width, Frames.Height);
        frame.Publish();
        frame.Publish();
    }

    private async Task ExpectAsync(SyphonClient client, byte[] pixels)
    {
        await Waits.UntilAsync(() => client.HasNewFrame, context.CancellationToken);
        Assert.IsTrue(client.TryReceive(out SyphonFrame frame));
        using (frame)
        {
            Assert.AreSequenceEqual(pixels, Frames.Read(in frame));
        }
    }
}
