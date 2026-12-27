using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NinePSharp.Constants;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>The ramfs a namespace mounts on /tmp, on a silo that collects an idle grain in seconds.</summary>
public sealed class FogRamGrainTests : IAsyncLifetime
{
    private const uint Directory = (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111;
    private const uint Plain = 0b110_110_110;
    private static readonly ResourceOperationContextModel Glenda = new(new ResourceOperationIdModel("test", 1), 1, "glenda");
    private static readonly ResourceOperationContextModel Other = new(new ResourceOperationIdModel("test", 2), 2, "other");
    private readonly ResourceHandleModel root = FogRam.Root("t");
    private IHost? host;

    private IGrainFactory Grains => host!.Services.GetRequiredService<IGrainFactory>();

    private IFogRamGrain Ram => Grains.GetGrain<IFogRamGrain>("t");

    public async Task InitializeAsync()
    {
        host = new HostBuilder().UseOrleans(silo =>
        {
            silo.UseLocalhostClustering(Free(), Free());
            silo.Configure<GrainCollectionOptions>(options =>
            {
                options.CollectionQuantum = TimeSpan.FromMilliseconds(500);
                options.CollectionAge = TimeSpan.FromSeconds(1);
            });
        }).Build();
        await host.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await host!.StopAsync();
        host.Dispose();
    }

    [Fact]
    public async Task FilesAreMadeWrittenReadAndRemoved()
    {
        ResourceOpenHandleModel made = await Ram.CreateAndOpenAsync(root, "f", Plain, NinePConstants.ORDWR, Glenda);
        Assert.Equal(5u, await Ram.WriteAsync(made, 0, Encoding.UTF8.GetBytes("hello"), Glenda));
        Assert.Equal("ell", Encoding.UTF8.GetString(await Ram.ReadAsync(made, 1, 3)));

        ResourceHandleModel found = (await Ram.WalkAsync(root, "f"))!;
        Assert.Equal(made.Resource.Identity, found.Identity);
        Assert.Equal(("ramfs", "t"), (found.Identity.Provider, found.Identity.Device));
        ResourceStatModel stat = await Ram.StatAsync(found);
        Assert.Equal(("f", 5ul, "glenda", found.Identity), (stat.Name, stat.Length, stat.User, stat.Resource.Identity));
        Assert.Equal(stat, await Ram.StatOpenAsync(made));
        ResourceDirectoryEntryModel entry = Assert.Single(await Ram.ReadDirectoryAsync(root));
        Assert.Equal(("f", found.Identity), (entry.Name, entry.Handle.Identity));

        ResourceOpenHandleModel again = await Ram.OpenAsync(found, NinePConstants.OREAD, Glenda);
        Assert.Equal(found.Identity, again.Resource.Identity);
        Assert.Equal("hello", Encoding.UTF8.GetString(await Ram.ReadAsync(again, 0, 99)));
        await Ram.RemoveAsync(found, null, Glenda);
        Assert.Null(await Ram.WalkAsync(root, "f"));
    }

    [Fact]
    public async Task ADirectoryKnowsItsParent()
    {
        ResourceHandleModel d = await Ram.CreateAsync(root, "d", directoryEntry: true);
        ResourceHandleModel e = await Ram.CreateAsync(d, "e", directoryEntry: true);
        Assert.Equal(d.Identity, (await Ram.GetParentAsync(e))!.Identity);
        Assert.Equal(root.Identity, (await Ram.GetParentAsync(d))!.Identity);
        Assert.Null(await Ram.GetParentAsync(root));
    }

    [Fact]
    public async Task WhatRamfsRefusesReachesTheCallerAsAnError()
    {
        ResourceOpenHandleModel made = await Ram.CreateAndOpenAsync(root, "f", 0b110_000_000, NinePConstants.OREAD, Glenda);
        ResourceWStatModel rename = ResourceWStat.Unchanged().ToModel() with { Name = "g" };
        Assert.Equal(
            "file already exists",
            (await Assert.ThrowsAsync<ResourceCreateRejectedGrainException>(() => Ram.CreateAndOpenAsync(root, "f", Plain, NinePConstants.OREAD, Glenda))).Message);
        Assert.Equal(
            "not owner",
            (await Assert.ThrowsAsync<ResourceWStatRejectedGrainException>(() => Ram.WStatAsync(made.Resource, rename with { Name = string.Empty, Mode = 0 }, Other))).Message);
        Assert.Equal(
            "permission denied",
            (await Assert.ThrowsAsync<IOException>(() => Ram.OpenAsync(made.Resource, NinePConstants.OREAD, Other))).Message);

        Assert.Equal(rename.EncodedLength, await Ram.WStatOpenAsync(made, rename, Glenda));
        Assert.NotNull(await Ram.WalkAsync(root, "g"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItsFilesKeepItWhileItHasAny(bool created)
    {
        ResourceHandleModel file = created
            ? await Ram.CreateAsync(root, "f", directoryEntry: false)
            : (await Ram.CreateAndOpenAsync(root, "f", Plain, NinePConstants.OREAD, Glenda)).Resource;
        await Task.Delay(4000);
        Assert.Equal("f", (await Ram.StatAsync(file)).Name);

        // One file's end does not end the others.
        await Ram.RemoveAsync(await Ram.CreateAsync(root, "g", directoryEntry: false), null, Glenda);
        await Task.Delay(4000);
        Assert.Equal("f", (await Ram.StatAsync(file)).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptiedItIsCollectedAndItsOldHandlesNameNothing(bool closing)
    {
        ResourceHandleModel file;
        if (closing)
        {
            ResourceOpenHandleModel made = await Ram.CreateAndOpenAsync(root, "f", Plain, (byte)(NinePConstants.OWRITE | NinePConstants.ORCLOSE), Glenda);
            await Ram.ClunkAsync(made, Glenda);
            file = made.Resource;
        }
        else
        {
            file = await Ram.CreateAsync(root, "f", directoryEntry: false);
            await Ram.RemoveAsync(file, null, Glenda);
        }

        Assert.Equal("f", (await Ram.StatAsync(file)).Name);
        await CollectedAsync();
        await Ram.CreateAsync(root, "other", directoryEntry: false);
        Assert.Equal("device shut down", (await Assert.ThrowsAsync<IOException>(() => Ram.StatAsync(file))).Message);
    }

    // The collector comes round several times while there is a file, and must still come back for the
    // grain once there is none.
    [Fact]
    public async Task EmptiedAfterALongTimeItIsCollectedStill()
    {
        ResourceHandleModel file = await Ram.CreateAsync(root, "f", directoryEntry: false);
        await Task.Delay(4000);
        await Ram.RemoveAsync(file, null, Glenda);
        await CollectedAsync();
        await Ram.CreateAsync(root, "other", directoryEntry: false);
        Assert.Equal("device shut down", (await Assert.ThrowsAsync<IOException>(() => Ram.StatAsync(file))).Message);
    }

    private static int Free()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    // Until the silo has no activation of the grain: it is asked of the silo, as a call to the grain
    // would keep it, and the collector comes round in its own time.
    private async Task CollectedAsync()
    {
        IManagementGrain silos = Grains.GetGrain<IManagementGrain>(0);
        GrainId id = Ram.GetGrainId();
        for (int i = 0; i < 300; i++)
        {
            if ((await silos.GetDetailedGrainStatistics()).All(active => active.GrainId != id))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail("the emptied file system was never collected");
    }
}
