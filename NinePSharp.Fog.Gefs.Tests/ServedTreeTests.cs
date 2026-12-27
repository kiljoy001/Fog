using System.Text;
using Microsoft.Extensions.Time.Testing;
using NinePSharp.Constants;
using NinePSharp.Fog.Gefs.Tests.Support;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

/// <summary>The trees a server holds: what a hold keeps, what a release lets go, and what differs between two.</summary>
public sealed class ServedTreeTests : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private readonly FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
    private readonly MemoryDevice device = new(1600);
    private readonly Store store;
    private readonly GefsServer server;

    public ServedTreeTests()
    {
        store = Store.Ream(device, 2, "adm", clock);
        server = new GefsServer(device, store, StoreContext.InGroup, clock);
    }

    public void Dispose() => server.Dispose();

    [Fact]
    public void AServerReamedOnADeviceHasTheArenasItsSizeAsksFor()
    {
        var blank = new MemoryDevice(1600);
        using (GefsServer reamed = GefsServer.Ream(blank, "glenda", StoreContext.InGroup, clock))
        {
            Assert.Equal("glenda", reamed.Attach("main", "glenda").Owner);
        }

        Assert.Equal(8, Store.Open(blank).Allocator.Arenas.Count);
    }

    [Fact]
    public async Task EveryKindOfDifferenceBetweenTwoTreesIsNamed()
    {
        GefsFs files = server.Attach("main", "adm");
        await WriteAsync(files, files.Root, "same", "same");
        await WriteAsync(files, files.Root, "longer", "a");
        await WriteAsync(files, files.Root, "remade", "x");
        await WriteAsync(files, files.Root, "touched", "x");
        await WriteAsync(files, files.Root, "becomes", "x");
        await WriteAsync(files, await DirectoryAsync(files, files.Root, "kept"), "inner", "x");
        await WriteAsync(files, await DirectoryAsync(files, files.Root, "old"), "leaf", "x");
        server.Snap("main", "before", mutable: false);

        await WriteAsync(files, files.Root, "longer", "ab");
        await RemoveAsync(files, files.Root, "remade");
        await WriteAsync(files, files.Root, "remade", "x");
        await RemoveAsync(files, files.Root, "becomes");
        await DirectoryAsync(files, files.Root, "becomes");
        await RemoveAsync(files, await WalkAsync(files, files.Root, "kept"), "inner");
        await RemoveAsync(files, await WalkAsync(files, files.Root, "old"), "leaf");
        await RemoveAsync(files, files.Root, "old");
        await WriteAsync(files, await DirectoryAsync(files, files.Root, "new"), "leaf", "x");
        clock.Advance(TimeSpan.FromSeconds(1));
        await WriteAsync(files, files.Root, "touched", "y");
        server.Snap("main", "after", mutable: false);

        Assert.Equal(
            ["d /becomes", "a /becomes", "d /kept/inner", "m /longer", "a /new", "a /new/leaf", "d /old", "d /old/leaf", "m /remade", "m /touched"],
            server.Changes("before", "after"));

        // Looking at them held neither: both can be deleted.
        server.Delete("before");
        server.Delete("after");
        Assert.DoesNotContain(server.Labels(), l => l.Name is "before" or "after");
    }

    [Fact]
    public void ASnapshotAFidHoldsCannotBeDeleted()
    {
        server.Snap("main", "copy", mutable: false);
        GefsFs held = server.Attach("copy", "adm");

        Assert.Equal("snap -- is currently mounted", Assert.Throws<GefsException>(() => server.Delete("copy")).Message);
        Assert.Equal("snap -- is currently mounted", Assert.Throws<GefsException>(() => Main().Delete("main")).Message);

        server.Release(held);
        server.Delete("copy");
        Assert.Equal(["empty", "main"], server.Labels().Select(l => l.Name).Order(StringComparer.Ordinal));

        GefsServer Main()
        {
            server.Attach("main", "adm");
            return server;
        }
    }

    [Fact]
    public async Task ATreeNobodyServesIsRolledBackAndLetGo()
    {
        GefsFs files = server.Attach("main", "adm");
        await WriteAsync(files, files.Root, "f", "one");
        server.Snap("main", "work", mutable: true);
        server.Snap("main", "good", mutable: false);

        await server.Rollback("work", "good");

        server.Delete("work");
        Assert.DoesNotContain(server.Labels(), l => l.Name == "work");
    }

    // What a rollback takes away goes with it, changes never committed too: the snapshot the tree was
    // is gone, no block is lost, and the fork put in its place writes in a generation after its own.
    [Fact]
    public async Task ARollbackLeavesNothingOfWhatItTookAway()
    {
        server.Snap("main", "work", mutable: true);
        server.Snap("main", "good", mutable: false);
        long before = store.FindLabel("work")!.Value.Gen;
        GefsFs files = server.Attach("work", "adm");
        await WriteAsync(files, files.Root, "f", "never committed");

        await server.Rollback("work", "good");

        Assert.Null(await files.WalkAsync(files.Root, "f", CancellationToken.None));
        long fork = store.FindLabel("work")!.Value.Gen;
        Assert.True(store.Mount("work").Gen > fork);
        Assert.Equal("internal error", Assert.Throws<GefsException>(() => store.Snapshot(before)).Message);

        // Nor is a tree left that had not changed.
        await server.Rollback("work", "good");
        Assert.Equal("internal error", Assert.Throws<GefsException>(() => store.Snapshot(fork)).Message);
        server.Release(files);
        server.Dispose();
        Accounting.Check(Store.Open(device));
    }

    [Fact]
    public async Task ARollbackNamesATreeThatIsThereAndNotReserved()
    {
        Assert.Equal("snap -- reserved name", (await Assert.ThrowsAsync<GefsException>(() => server.Rollback("empty", "main"))).Message);
        Assert.Equal("snap -- does not exist", (await Assert.ThrowsAsync<GefsException>(() => server.Rollback("nowhere", "main"))).Message);
    }

    // An open that fails leaves no file open for a rollback to be refused by.
    [Fact]
    public async Task AFailedOpenDoesNotHoldOffARollback()
    {
        server.Snap("main", "work", mutable: true);
        GefsFs files = server.Attach("work", "adm");

        await Assert.ThrowsAnyAsync<Exception>(async () => await files.OpenAsync(files.Root, NinePConstants.OWRITE, Context(), CancellationToken.None));

        await server.Rollback("work", "main");
    }

    [Fact]
    public void LabelsSayWhichTreesTakeChanges()
    {
        server.Snap("main", "work", mutable: true);
        server.Snap("main", "good", mutable: false);

        Assert.Equal(
            [("empty", false), ("good", false), ("main", true), ("work", true)],
            server.Labels().Select(l => (l.Name, l.Mutable)).Order());
    }

    [Fact]
    public async Task ATreeTakenUpAgainBeforeTheTimerKeepsItsLaterChanges()
    {
        server.Release(server.Attach("main", "adm"));
        GefsFs again = server.Attach("main", "adm");
        clock.Advance(Tick);

        await WriteAsync(again, again.Root, "late", "kept");
        server.Sync();

        using var reopened = new GefsServer(device, Store.Open(device), StoreContext.InGroup, clock);
        GefsFs read = reopened.Attach("main", "adm");
        Assert.NotNull(await read.WalkAsync(read.Root, "late", CancellationToken.None));
    }

    [Fact]
    public async Task TheTimerLetsGoOfAReleasedTreeOnce()
    {
        server.Snap("main", "copy", mutable: false);
        server.Snap("main", "other", mutable: false);
        server.Release(server.Attach("copy", "adm"));
        server.Release(server.Attach("other", "adm"));
        clock.Advance(Tick);

        // Unmounted by the timer: the store itself would refuse a mounted one.
        store.Delete("other");

        // Nothing waits to be unmounted, so deleting has no commit to make first.
        GefsFs files = server.Attach("main", "adm");
        await WriteAsync(files, files.Root, "f", "x");
        long generation = store.Generation;
        server.Delete("copy");
        Assert.Equal(generation, store.Generation);
    }

    private static ResourceOperationContext Context() => new(new ResourceOperationId("served", 1), 1, "adm");

    private static async Task<ResourceHandle> WalkAsync(GefsFs files, ResourceHandle directory, string name)
        => (await files.WalkAsync(directory, name, CancellationToken.None))!;

    private static async Task<ResourceHandle> DirectoryAsync(GefsFs files, ResourceHandle directory, string name)
    {
        ResourceOpenHandle open = await files.CreateAndOpenAsync(directory, name, 0x80000000u | 0b111_101_101, NinePConstants.OREAD, Context(), CancellationToken.None);
        await files.ClunkAsync(open, Context(), CancellationToken.None);
        return await WalkAsync(files, directory, name);
    }

    private static async Task WriteAsync(GefsFs files, ResourceHandle directory, string name, string text)
    {
        ResourceOpenHandle open = await files.WalkAsync(directory, name, CancellationToken.None) is { } found
            ? await files.OpenAsync(found, NinePConstants.OWRITE, Context(), CancellationToken.None)
            : await files.CreateAndOpenAsync(directory, name, 0b110_110_110, NinePConstants.OWRITE, Context(), CancellationToken.None);
        await files.WriteAsync(open, 0, Encoding.UTF8.GetBytes(text), Context(), CancellationToken.None);
        await files.ClunkAsync(open, Context(), CancellationToken.None);
    }

    private static async Task RemoveAsync(GefsFs files, ResourceHandle directory, string name)
        => await files.RemoveAsync(await WalkAsync(files, directory, name), null, Context(), CancellationToken.None);
}
