using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

// A process's data plane as it combines the kernel's own devices with the namespace its group
// grains serve. Namespace traversal and mounted resources go to the group's plane; an open handle
// whose provider the kernel itself supplies, as a pipe's end, stays in this activation.
internal sealed class RoutingNamespaceDataPlane(
    INamespaceDataPlane group,
    LocalNamespaceDataPlane local,
    Func<string, bool> supplied) : INamespaceDataPlane
{
    public ValueTask<NamespaceChannel> AttachAsync(ResourceHandle root, CancellationToken cancellationToken)
        => group.AttachAsync(root, cancellationToken);

    public ValueTask<NamespaceWalkResult> WalkAsync(NamespaceChannel channel, IReadOnlyList<string> names, CancellationToken cancellationToken)
        => group.WalkAsync(channel, names, cancellationToken);

    public ValueTask<ResourceOpenHandle> OpenAsync(NamespaceChannel channel, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => AtChannel(channel).OpenAsync(channel, mode, context, cancellationToken);

    public ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle handle, ulong offset, uint count, CancellationToken cancellationToken)
        => At(handle.Resource).ReadAsync(handle, offset, count, cancellationToken);

    public ValueTask<IReadOnlyList<ResourceStat>> ReadDirectoryAsync(NamespaceChannel channel, CancellationToken cancellationToken)
        => group.ReadDirectoryAsync(channel, cancellationToken);

    public ValueTask<uint> WriteAsync(ResourceOpenHandle handle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
        => At(handle.Resource).WriteAsync(handle, offset, data, context, cancellationToken);

    public ValueTask<ResourceStat> StatAsync(NamespaceChannel channel, CancellationToken cancellationToken)
        => AtChannel(channel).StatAsync(channel, cancellationToken);

    public ValueTask<ResourceStat> StatAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
        => At(handle.Resource).StatAsync(handle, cancellationToken);

    public ValueTask<NamespaceCreateResult> CreateAndOpenAsync(NamespaceChannel channel, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => group.CreateAndOpenAsync(channel, name, permissions, mode, context, cancellationToken);

    public ValueTask ClunkAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
        => At(handle.Resource).ClunkAsync(handle, context, cancellationToken);

    public ValueTask RemoveAsync(NamespaceChannel channel, ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
        => group.RemoveAsync(channel, handle, context, cancellationToken);

    private INamespaceDataPlane At(ResourceHandle resource)
        => supplied(resource.Identity.Provider) ? local : group;

    private INamespaceDataPlane AtChannel(NamespaceChannel channel)
        => supplied(channel.Current.Identity.Provider) ? local : group;
}
