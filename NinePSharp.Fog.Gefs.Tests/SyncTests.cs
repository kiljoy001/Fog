using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Gefs.Tests.Support;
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

    private static ResourceOperationContext Context() => new(new ResourceOperationId("sync", 1), 1, "adm");
}
