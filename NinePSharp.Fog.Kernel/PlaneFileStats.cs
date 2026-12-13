using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

// Stat through the same routing as the namespace: the kernel's own devices use the local table,
// and a grain-backed resource asks the group plane. Fstat of an open handle goes to the provider
// that owns the handle, not to the local device table.
internal sealed class PlaneFileStats(INamespaceDataPlane plane, KernelFileStats local, Func<string, bool> supplied)
    : IFileStatOperations
{
    public ValueTask<ReadOnlyMemory<byte>> StatAsync(ResourceHandle resource, uint count, CancellationToken cancellationToken)
        => supplied(resource.Identity.Provider)
            ? local.StatAsync(resource, count, cancellationToken)
            : StatResourceAsync(resource, count, cancellationToken);

    public ValueTask<ReadOnlyMemory<byte>> StatAsync(ResourceOpenHandle handle, uint count, CancellationToken cancellationToken)
        => supplied(handle.Resource.Identity.Provider)
            ? local.StatAsync(handle, count, cancellationToken)
            : StatHandleAsync(handle, count, cancellationToken);

    public (ushort Type, uint Device) DeviceOf(ResourceHandle resource) => local.DeviceOf(resource);

    public ValueTask<uint> WStatAsync(ResourceHandle resource, ReadOnlyMemory<byte> stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => supplied(resource.Identity.Provider)
            ? local.WStatAsync(resource, stat, context, cancellationToken)
            : throw new NotSupportedException("wstat is not carried by the group namespace plane");

    public ValueTask<uint> WStatAsync(ResourceOpenHandle handle, ReadOnlyMemory<byte> stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => supplied(handle.Resource.Identity.Provider)
            ? local.WStatAsync(handle, stat, context, cancellationToken)
            : throw new NotSupportedException("wstat is not carried by the group namespace plane");

    private async ValueTask<ReadOnlyMemory<byte>> StatResourceAsync(ResourceHandle resource, uint count, CancellationToken cancellationToken)
    {
        NamespaceChannel channel = await plane.AttachAsync(resource, cancellationToken);
        ResourceStat stat = await plane.StatAsync(channel, cancellationToken);
        return KernelFileStats.Bound(KernelFileStats.Encode(KernelFileStats.ToStat(stat)), count);
    }

    private async ValueTask<ReadOnlyMemory<byte>> StatHandleAsync(ResourceOpenHandle handle, uint count, CancellationToken cancellationToken)
    {
        ResourceStat stat = await plane.StatAsync(handle, cancellationToken);
        return KernelFileStats.Bound(KernelFileStats.Encode(KernelFileStats.ToStat(stat)), count);
    }
}
