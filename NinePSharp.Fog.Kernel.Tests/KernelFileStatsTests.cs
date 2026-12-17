using NinePSharp.Constants;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class KernelFileStatsTests
{
    [Theory]
    [InlineData(60, 60)]
    [InlineData(59, 2)]
    public void AStatRecordComesWholeOnlyWhenTheBufferHoldsIt(uint count, int length)
        => Assert.Equal(length, KernelFileStats.Bound(new byte[60], count).Length);

    [Fact]
    public async Task PlaneFileStatsRoutesSuppliedAndGroupProviders()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var devices = new ProcessDevices(init, kernel.Files, kernel.Pipes, kernel.Slash, kernel.Mounts, kernel.Streams, kernel.Procs, kernel.Ip, kernel.Srv, kernel.Cap, null);
        var local = new KernelFileStats(devices);
        var plane = new RecordingPlane();
        var stats = new PlaneFileStats(plane, local, provider => provider == RootDevice.Provider);
        var fake = new ResourceHandle(new ResourceIdentity("fake", "#f", 0), QidType.QTFILE);
        var fakeHandle = new ResourceOpenHandle(fake, "fake-open", NinePConstants.OREAD, 0);
        var context = new ResourceOperationContext(new ResourceOperationId("plane", 1), 1, "eve");
        byte[] encoded = KernelFileStats.Encode(Process.NullDir);

        Stat group = Decode(await stats.StatAsync(fake, 65535, default));
        Assert.Equal(("group", (ushort)'f', 0u), (group.Name, group.Type, group.Dev));
        Assert.Equal((1, 1, 0), (plane.Attached, plane.ChannelStats, plane.HandleStats));
        Assert.Equal(2, (await stats.StatAsync(fake, 2, default)).Length);

        Stat opened = Decode(await stats.StatAsync(fakeHandle, 65535, default));
        Assert.Equal("opened", opened.Name);
        Assert.Equal((2, 2, 1), (plane.Attached, plane.ChannelStats, plane.HandleStats));

        NotSupportedException resourceWstat = await Assert.ThrowsAsync<NotSupportedException>(
            () => stats.WStatAsync(fake, encoded, context, default).AsTask());
        Assert.Equal("wstat is not carried by the group namespace plane", resourceWstat.Message);
        NotSupportedException handleWstat = await Assert.ThrowsAsync<NotSupportedException>(
            () => stats.WStatAsync(fakeHandle, encoded, context, default).AsTask());
        Assert.Equal("wstat is not carried by the group namespace plane", handleWstat.Message);

        Stat root = Decode(await stats.StatAsync(RootDevice.Root, 65535, default));
        Assert.Equal(("#/", (ushort)'/', 0u), (root.Name, root.Type, root.Dev));
        var rootHandle = new ResourceOpenHandle(RootDevice.Root, "root-open", NinePConstants.OREAD, 0);
        Assert.Equal("#/", Decode(await stats.StatAsync(rootHandle, 65535, default)).Name);
        Assert.Equal((2, 2, 1), (plane.Attached, plane.ChannelStats, plane.HandleStats));
        await Assert.ThrowsAsync<ResourceWStatRejectedException>(
            () => stats.WStatAsync(RootDevice.Root, encoded, context, default).AsTask());
        await Assert.ThrowsAsync<ResourceWStatRejectedException>(
            () => stats.WStatAsync(rootHandle, encoded, context, default).AsTask());
    }

    [Theory]
    [InlineData("srv", 's', 0u)]
    [InlineData("#c", 'c', 0u)]
    [InlineData("#c7", 'c', 7u)]
    [InlineData("#c12", 'c', 12u)]
    public void ADeviceSplitsItsLetterAndNumber(string device, char type, uint number)
        => Assert.Equal((type, number), KernelFileStats.Device(new ResourceHandle(new ResourceIdentity("p", device, 0), QidType.QTFILE)));

    private static Stat Decode(ReadOnlyMemory<byte> record)
    {
        int offset = 0;
        return new Stat(record.Span, ref offset);
    }

    private sealed class RecordingPlane : INamespaceDataPlane
    {
        public int Attached { get; private set; }

        public int ChannelStats { get; private set; }

        public int HandleStats { get; private set; }

        public ValueTask<NamespaceChannel> AttachAsync(ResourceHandle root, CancellationToken cancellationToken)
        {
            Attached++;
            return ValueTask.FromResult(NamespaceChannel.Restore([new ChannelFrame("/", root)]));
        }

        public ValueTask<ResourceStat> StatAsync(NamespaceChannel channel, CancellationToken cancellationToken)
        {
            ChannelStats++;
            return ValueTask.FromResult(new ResourceStat(channel.Current, "group", 0b110_100_100, 0, 0, 0, "eve", "eve", "eve"));
        }

        public ValueTask<ResourceStat> StatAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
        {
            HandleStats++;
            return ValueTask.FromResult(new ResourceStat(handle.Resource, "opened", 0b110_100_100, 0, 0, 0, "eve", "eve", "eve"));
        }

        public ValueTask<NamespaceWalkResult> WalkAsync(NamespaceChannel channel, IReadOnlyList<string> names, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<ResourceOpenHandle> OpenAsync(NamespaceChannel channel, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle handle, ulong offset, uint count, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<ResourceStat>> ReadDirectoryAsync(NamespaceChannel channel, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<uint> WriteAsync(ResourceOpenHandle handle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<NamespaceCreateResult> CreateAndOpenAsync(NamespaceChannel channel, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask ClunkAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask RemoveAsync(NamespaceChannel channel, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
