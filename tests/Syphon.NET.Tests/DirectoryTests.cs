using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Syphon.NET.Tests;

/// <summary>The servers a directory lists, and what it reports as they come and go.</summary>
[TestClass]
[OSCondition(OperatingSystems.OSX)]
public sealed class DirectoryTests(TestContext context)
{
    [TestMethod]
    public async Task AServer_IsAnnounced_Renamed_AndRetired()
    {
        using SyphonServerDirectory directory = new();
        SyphonServer server = new(Frames.UniqueName("directory"));
        SyphonServerDescription first = server.Description;
        Task<SyphonServerDescription> announced = Next(
            h => directory.ServerAnnounced += h,
            first.Id
        );
        Task<SyphonServerDescription> updated = Next(h => directory.ServerUpdated += h, first.Id);
        Task<SyphonServerDescription> retired = Next(h => directory.ServerRetired += h, first.Id);

        Assert.AreEqual(first, await announced.Within(context.CancellationToken));
        Assert.Contains(first, directory.Servers);

        server.Name = Frames.UniqueName("directory renamed");
        SyphonServerDescription second = await updated.Within(context.CancellationToken);
        Assert.AreEqual(server.Description, second);
        Assert.AreNotEqual(first, second);
        Assert.Contains(second, directory.Servers);
        Assert.DoesNotContain(first, directory.Servers);

        server.Dispose();
        Assert.AreEqual(second, await retired.Within(context.CancellationToken));
        Assert.DoesNotContain(second, directory.Servers);
    }

    [TestMethod]
    [SuppressMessage(
        "Reliability",
        "CA2025",
        Justification = "The wait is over before the directory goes."
    )]
    public async Task WaitForServerAsync_FindsListedAndLaterServers()
    {
        using SyphonServer early = new(Frames.UniqueName("early"));
        using SyphonServerDirectory directory = new();
        Assert.AreEqual(early.Description, await FindAsync(directory, early.Name));

        string name = Frames.UniqueName("late");
        Task<SyphonServerDescription> waiting = FindAsync(directory, name);
        Assert.IsFalse(waiting.IsCompleted);
        using SyphonServer late = new(name);
        Assert.AreEqual(late.Description, await waiting);
    }

    [TestMethod]
    public async Task WatchAsync_StartsWithTheList_AndFollowsChanges()
    {
        using SyphonServerDirectory directory = new();
        await using IAsyncEnumerator<ImmutableArray<SyphonServerDescription>> lists = directory
            .WatchAsync(context.CancellationToken)
            .GetAsyncEnumerator(context.CancellationToken);
        Assert.IsTrue(await lists.MoveNextAsync());

        using (SyphonServer server = new(Frames.UniqueName("watch")))
        {
            SyphonServerDescription description = server.Description;
            await UntilAsync(lists, servers => servers.Contains(description));
        }

        await UntilAsync(lists, static servers =>
            !servers.Any(static s => s.Name.Contains(" watch ", StringComparison.Ordinal))
        );
    }

    [TestMethod]
    public async Task Disposal_EndsWaitsAndWatches_AndRefusesUse()
    {
        SyphonServerDirectory directory = new();
        await using IAsyncEnumerator<ImmutableArray<SyphonServerDescription>> lists = directory
            .WatchAsync(context.CancellationToken)
            .GetAsyncEnumerator(context.CancellationToken);
        Assert.IsTrue(await lists.MoveNextAsync());
        Task<SyphonServerDescription> waiting = directory.WaitForServerAsync(
            static _ => false,
            context.CancellationToken
        );

        directory.Dispose();
        directory.Dispose();

        await UntilEndAsync(lists);
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() =>
            waiting.Within(context.CancellationToken)
        );
        Assert.ThrowsExactly<ObjectDisposedException>(directory.Refresh);
        Assert.ThrowsExactly<ObjectDisposedException>(() =>
            directory.WatchAsync(context.CancellationToken)
        );
    }

    private static Task<SyphonServerDescription> Next(
        Action<EventHandler<SyphonServerDescription>> subscribe,
        string id
    )
    {
        TaskCompletionSource<SyphonServerDescription> next = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        subscribe(
            (_, server) =>
            {
                if (string.Equals(server.Id, id, StringComparison.Ordinal))
                {
                    next.TrySetResult(server);
                }
            }
        );
        return next.Task;
    }

    private Task<SyphonServerDescription> FindAsync(SyphonServerDirectory directory, string name) =>
        directory
            .WaitForServerAsync(
                s => string.Equals(s.Name, name, StringComparison.Ordinal),
                context.CancellationToken
            )
            .Within(context.CancellationToken);

    private async Task UntilAsync(
        IAsyncEnumerator<ImmutableArray<SyphonServerDescription>> lists,
        Func<ImmutableArray<SyphonServerDescription>, bool> condition
    )
    {
        while (!condition(lists.Current))
        {
            Assert.IsTrue(await lists.MoveNextAsync().AsTask().Within(context.CancellationToken));
        }
    }

    private async Task UntilEndAsync(
        IAsyncEnumerator<ImmutableArray<SyphonServerDescription>> lists
    )
    {
        bool more;
        do
        {
            more = await lists.MoveNextAsync().AsTask().Within(context.CancellationToken);
        } while (more);
    }
}
