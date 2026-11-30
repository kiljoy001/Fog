using NinePSharp.Constants;
using NinePSharp.Fog.Storage;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class SyncTests
{
    [Fact]
    public async Task ASyncOnAWrittenDescriptorAsksTheDurableStore()
    {
        var files = new DurableFiles();
        Process init = await Boot(files);
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.WriteAsync(fd, "kept"u8.ToArray());

        await init.SyncAsync(fd);

        Assert.Equal(1, files.Syncs);
    }

    [Fact]
    public async Task ASyncOnADescriptorNotOpenForWritingDoesNothing()
    {
        var files = new DurableFiles();
        Process init = await Boot(files);
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.OWRITE, 0b110_110_110);
        await init.CloseAsync(fd);
        int read = await init.OpenAsync("/tmp/f", NinePConstants.OREAD);

        await init.SyncAsync(read);

        Assert.Equal(0, files.Syncs);
    }

    [Fact]
    public async Task ASyncOnAProviderWithoutDurabilityIsNotSupported()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(async () => await init.SyncAsync(fd));

        Assert.Equal(Errors.NotSupported, error.Message);
    }

    [Fact]
    public async Task ASyncOnADescriptorThatIsNotOpenIsBadFd()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(async () => await init.SyncAsync(9));

        Assert.Equal(Errors.BadFd, error.Message);
    }

    private static Task<Process> Boot(DurableFiles files)
        => new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "none").BootAsync();

    // A ramfs that promises durability, so the kernel's sync path can be seen asking it.
    private sealed class DurableFiles : IResourceDataOperations, IResourceWStatOperations, IDurableStore
    {
        private readonly RamFs files = new("ram", "#R", "none");

        public int Syncs { get; private set; }

        public ResourceHandle Root => files.Root;

        public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
            => files.WalkAsync(directory, name, cancellationToken);

        public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
            => files.ReadDirectoryAsync(directory, cancellationToken);

        public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
            => files.CreateAsync(directory, name, directoryEntry, cancellationToken);

        public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.OpenAsync(resource, mode, context, cancellationToken);

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle handle, ulong offset, uint count, CancellationToken cancellationToken)
            => files.ReadAsync(handle, offset, count, cancellationToken);

        public ValueTask<uint> WriteAsync(ResourceOpenHandle handle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.WriteAsync(handle, offset, data, context, cancellationToken);

        public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
            => files.StatAsync(resource, cancellationToken);

        public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.CreateAndOpenAsync(directory, name, permissions, mode, context, cancellationToken);

        public ValueTask ClunkAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.ClunkAsync(handle, context, cancellationToken);

        public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? handle, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.RemoveAsync(resource, handle, context, cancellationToken);

        public ValueTask<uint> WStatAsync(ResourceHandle resource, ResourceWStat stat, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.WStatAsync(resource, stat, context, cancellationToken);

        public ValueTask<uint> WStatOpenAsync(ResourceOpenHandle handle, ResourceWStat stat, ResourceOperationContext context, CancellationToken cancellationToken)
            => files.WStatOpenAsync(handle, stat, context, cancellationToken);

        public ValueTask SyncAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
        {
            Syncs++;
            return ValueTask.CompletedTask;
        }
    }
}
