using System.Text;
using Microsoft.Extensions.Time.Testing;
using NinePSharp.Constants;
using NinePSharp.Fog.Gefs.Tests.Support;
using NinePSharp.Interfaces;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

public sealed class SyncTests
{
    [Fact]
    public async Task SyncCommitsAFileSoAReopenedStoreHoldsIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gefs-sync-{Guid.NewGuid():N}");
        try
        {
            using (GefsServer server = GefsServer.Create(path, 512, 1, "adm", (user, group) => user == group, TimeProvider.System))
            {
                GefsFs files = server.Attach("main", "adm");
                ResourceOperationContext context = Context();
                ResourceOpenHandle open = await files.CreateAndOpenAsync(files.Root, "out", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
                await files.WriteAsync(open, 0, "kept"u8.ToArray(), context, CancellationToken.None);
                await files.SyncAsync(open, context, CancellationToken.None);
                await files.ClunkAsync(open, context, CancellationToken.None);
            }

            using (GefsServer server = GefsServer.Open(path, (user, group) => user == group, TimeProvider.System))
            {
                GefsFs files = server.Attach("main", "adm");
                ResourceOperationContext context = Context();
                ResourceHandle file = await files.WalkAsync(files.Root, "out", CancellationToken.None) ?? throw new Xunit.Sdk.XunitException("out is missing");
                ResourceOpenHandle open = await files.OpenAsync(file, NinePConstants.OREAD, context, CancellationToken.None);
                Assert.Equal("kept", Encoding.UTF8.GetString((await files.ReadAsync(open, 0, 16, CancellationToken.None)).Span));
                await files.ClunkAsync(open, context, CancellationToken.None);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SyncCommitsTheStoreBeforeTheFileIsClunked()
    {
        var device = new MemoryDevice(512);
        Store store = Store.Ream(device, 1, "adm", TimeProvider.System);
        using var server = new GefsServer(device, store, (user, group) => user == group, TimeProvider.System);
        GefsFs files = server.Attach("main", "adm");
        ResourceOperationContext context = Context();
        ResourceOpenHandle open = await files.CreateAndOpenAsync(files.Root, "out", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
        await files.WriteAsync(open, 0, "kept"u8.ToArray(), context, CancellationToken.None);
        long generation = store.Generation;
        int writes = device.Writes;
        Assert.True(store.Changed);

        await files.SyncAsync(open, context, CancellationToken.None);

        Assert.True(store.Generation > generation);
        Assert.True(device.Writes > writes);
        Assert.False(store.Changed);
        await files.ClunkAsync(open, context, CancellationToken.None);
    }

    [Fact]
    public async Task CreatingAnExclusiveFileClaimsItUntilClunked()
    {
        (GefsServer server, Store _, MemoryDevice _) = NewServer();
        using (server)
        {
            GefsFs files = server.Attach("main", "adm");
            ResourceOperationContext context = Context();
            ResourceOpenHandle created = await files.CreateAndOpenAsync(files.Root, "lock", 0x20000000u | 0b110_110_110, NinePConstants.ORDWR, context, CancellationToken.None);
            ResourceHandle lockHandle = (await files.WalkAsync(files.Root, "lock", CancellationToken.None))!;

            IOException error = await Assert.ThrowsAsync<IOException>(() => files.OpenAsync(lockHandle, NinePConstants.OREAD, context, CancellationToken.None).AsTask());
            Assert.Equal("open/create -- file is locked", error.Message);

            await files.ClunkAsync(created, context, CancellationToken.None);
            ResourceOpenHandle second = await files.OpenAsync(lockHandle, NinePConstants.OREAD, context, CancellationToken.None);
            await files.ClunkAsync(second, context, CancellationToken.None);
        }
    }

    [Fact]
    public async Task APlainFileMadeExclusiveByWstatCanBeOpened()
    {
        (GefsServer server, Store _, MemoryDevice _) = NewServer();
        using (server)
        {
            GefsFs files = server.Attach("main", "adm");
            ResourceOperationContext context = Context();
            ResourceOpenHandle created = await files.CreateAndOpenAsync(files.Root, "plain", 0b110_110_110, NinePConstants.ORDWR, context, CancellationToken.None);
            await files.WStatOpenAsync(created, ResourceWStat.Unchanged() with { Mode = 0x20000000u | 0b110_110_110 }, context, CancellationToken.None);
            ResourceHandle handle = (await files.WalkAsync(files.Root, "plain", CancellationToken.None))!;

            ResourceOpenHandle second = await files.OpenAsync(handle, NinePConstants.OREAD, context, CancellationToken.None);

            await files.ClunkAsync(second, context, CancellationToken.None);
            await files.ClunkAsync(created, context, CancellationToken.None);
        }
    }

    [Fact]
    public async Task SyncCommitsAndWrapsACommitFailure()
    {
        (GefsServer server, Store store, MemoryDevice device) = NewServer();
        using (server)
        {
            GefsFs files = server.Attach("main", "adm");
            ResourceOperationContext context = Context();
            ResourceOpenHandle open = await files.CreateAndOpenAsync(files.Root, "out", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
            long before = store.Generation;

            await files.SyncAsync(open, context, CancellationToken.None);
            Assert.Equal(before + 1, store.Generation);

            await files.ClunkAsync(open, context, CancellationToken.None);
            ResourceOpenHandle changed = await files.CreateAndOpenAsync(files.Root, "again", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
            await files.WriteAsync(changed, 0, "x"u8.ToArray(), context, CancellationToken.None);
            device.FailWrites();
            Assert.ThrowsAny<Exception>(() => store.Commit());

            IOException error = await Assert.ThrowsAsync<IOException>(() => files.SyncAsync(changed, context, CancellationToken.None).AsTask());
            Assert.Equal("file system read only", error.Message);
        }
    }

    [Fact]
    public void SnapshottingACleanMutableTreeLeavesItsGeneration()
    {
        (GefsServer server, Store store, MemoryDevice _) = NewServer();
        using (server)
        {
            store.Mount("main");
            long before = store.FindLabel("main")!.Value.Gen;

            store.Tag("main", "copy", false);

            Assert.Equal(before, store.FindLabel("copy")!.Value.Gen);
        }
    }

    [Fact]
    public void ADeadlistOfExactlyOneBlockDoesNotStartASecond()
    {
        (GefsServer server, Store store, MemoryDevice _) = NewServer();
        using (server)
        {
            Tree tree = store.Mount("main");
            long gen = tree.Gen;
            int entries = (Format.BlockSize - Blk.LogHeaderSize) / 8;
            for (int i = 1; i <= entries; i++)
            {
                store.Kill(tree, new Bptr(i * Format.BlockSize, default, 1));
            }

            store.Commit();

            Assert.Equal(1, store.DeadlistBlocks(gen, 1));
        }
    }

    [Fact]
    public async Task RemovingAFailedOpenFidReleasesItsExclusiveClaim()
    {
        (GefsServer server, Store _, MemoryDevice _) = NewServer();
        using (server)
        {
            GefsFs adm = server.Attach("main", "adm");
            ResourceOpenHandle created = await adm.CreateAndOpenAsync(adm.Root, "lock", 0x20000000u | 0b110_110_110, NinePConstants.ORDWR, Context(), CancellationToken.None);
            await adm.ClunkAsync(created, Context(), CancellationToken.None);
            var client = new NinePClient(server, () => Task.FromResult<IGefsAuth>(new ScriptedAuth()));
            Assert.Equal("Rversion 8216 9P2000", await RpcAsync(client, "Tversion 8216 9P2000"));
            Assert.Equal("Rauth auth", await RpcAsync(client, "Tauth 100 glenda main"));
            Assert.Equal("Rwrite 6", await RpcAsync(client, "Twrite 100 0 glenda"));
            Assert.Equal("Rattach dir", await RpcAsync(client, "Tattach 1 100 glenda main"));
            Assert.Equal("Rclunk", await RpcAsync(client, "Tclunk 100"));
            Assert.Equal("Rwalk file", await RpcAsync(client, "Twalk 1 2 lock"));
            Assert.Equal("Ropen file 8216", await RpcAsync(client, "Topen 2 0"));

            Assert.Equal("Rerror permission denied", await RpcAsync(client, "Tremove 2"));
            Assert.Equal("Rwalk file", await RpcAsync(client, "Twalk 1 3 lock"));
            Assert.Equal("Ropen file 8216", await RpcAsync(client, "Topen 3 0"));
            client.HangUp();
            await client.Serving.WaitAsync(Bounded.Limit);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SiblingBalanceIsStrictAtExactLeafSpace(bool siblingOnLeft)
    {
        var store = new MemoryStore();
        Blk sibling = store.New(BlockType.Leaf);
        for (int i = 0; i < 23; i++)
        {
            sibling.SetValue(Key((siblingOnLeft ? 1 : 200) + i), new byte[512]);
        }

        sibling.SetValue(Key((siblingOnLeft ? 1 : 200) + 23), new byte[8]);
        store.Enqueue(sibling);
        Blk target = store.New(BlockType.Leaf);
        for (int i = 0; i < 10; i++)
        {
            target.SetValue(Key(100 + i), Array.Empty<byte>());
        }

        store.Enqueue(target);
        Blk root = store.New(BlockType.Pivot);
        if (siblingOnLeft)
        {
            root.SetPointer(Key(1), sibling.Pointer, sibling.Fill);
            root.SetPointer(Key(100), target.Pointer, target.Fill);
        }
        else
        {
            root.SetPointer(Key(100), target.Pointer, target.Fill);
            root.SetPointer(Key(200), sibling.Pointer, sibling.Fill);
        }

        int[] sizes = [512, 512, 512, 512, 512, 512, 512, 512, 96, 96];
        for (int i = 0; i < sizes.Length; i++)
        {
            root.SetMessage(new Message(MessageOp.Insert, Key(100 + i), new byte[sizes[i]]));
        }

        store.Enqueue(root);
        var tree = new Tree(store, root.Pointer, 2);
        tree.Upsert([.. Enumerable.Range(300, 8).Select(n => new Message(MessageOp.Insert, Key(n), new byte[512]))]);

        Blk after = store.Get(tree.Root);
        int[] children = [.. Enumerable.Range(0, after.ValueCount).Select(i => store.Get(Blk.GetPointer(after.GetValue(i).Value).Pointer).ValueCount)];
        Assert.Equal(siblingOnLeft ? [24, 10] : [10, 24], children);
    }

    [Fact]
    public async Task ClosingTheServerWaitsForTheTimersCommit()
    {
        var clock = new LateTimer();
        var device = new MemoryDevice(1600);
        Store store = Store.Ream(device, 2, "adm", clock);
        var server = new GefsServer(device, store, StoreContext.InGroup, clock);
        await WriteOutAsync(server);
        device.HoldNext("flush");
        Task tick = Task.Run(clock.Fire);
        device.WaitHeld("flush");

        // The commit has taken the changes, so the store no longer says it has any.
        Assert.False(store.Changed);
        Task closing = Task.Run(server.Dispose);
        await Assert.ThrowsAsync<TimeoutException>(() => closing.WaitAsync(TimeSpan.FromMilliseconds(300)));

        device.Let("flush");
        await tick.WaitAsync(Bounded.Limit);
        await closing.WaitAsync(Bounded.Limit);
        Assert.Null(server.Failure);
    }

    [Fact]
    public async Task ATimerThatFiresOnceTheServerIsClosedWritesNothing()
    {
        var clock = new LateTimer();
        var device = new MemoryDevice(1600);
        Store store = Store.Ream(device, 2, "adm", clock);
        var server = new GefsServer(device, store, StoreContext.InGroup, clock);
        GefsFs files = await WriteOutAsync(server);
        server.Dispose();
        Assert.False(clock.Made!.Change(TimeSpan.FromHours(1), Timeout.InfiniteTimeSpan), "the timer is let go");

        // A change made as the server closes, too late for its last commit.
        ResourceOperationContext context = Context();
        await files.CreateAndOpenAsync(files.Root, "late", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
        Assert.True(store.Changed);
        int before = device.Writes;
        clock.Fire();
        Assert.Equal(before, device.Writes);
        Assert.True(store.Changed);
    }

    private static async Task<GefsFs> WriteOutAsync(GefsServer server)
    {
        GefsFs files = server.Attach("main", "adm");
        ResourceOperationContext context = Context();
        ResourceOpenHandle open = await files.CreateAndOpenAsync(files.Root, "out", 0b110_110_110, NinePConstants.OWRITE, context, CancellationToken.None);
        await files.WriteAsync(open, 0, "kept"u8.ToArray(), context, CancellationToken.None);
        await files.ClunkAsync(open, context, CancellationToken.None);
        return files;
    }

    private static byte[] Key(int n) => [0x10, (byte)(n >> 8), (byte)n];

    private static (GefsServer Server, Store Store, MemoryDevice Device) NewServer()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var device = new MemoryDevice(1600);
        Store store = Store.Ream(device, 2, "adm", clock);
        return (new GefsServer(device, store, StoreContext.InGroup, clock), store, device);
    }

    private static async Task<string> RpcAsync(NinePClient client, string request)
        => NinePClient.Text(await client.RpcAsync(request));

    private static ResourceOperationContext Context() => new(new ResourceOperationId("sync", 1), 1, "adm");

    // A clock whose timers fire when a test says, even one already let go: a system timer's callback
    // may have started, or be waiting for a thread, as its timer is disposed.
    private sealed class LateTimer : TimeProvider
    {
        private Action? fire;

        internal ITimer? Made { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            fire = () => callback(state);
            return Made = base.CreateTimer(_ => { }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        internal void Fire() => fire!();
    }
}
