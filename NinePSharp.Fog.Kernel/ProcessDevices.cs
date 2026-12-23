using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

internal sealed class ProcessDevices(Process caller, IResourceDataOperations files, PipeDevice pipes, RootDevice slash, MountDevice mounts, StreamDevice streams, ProcDevice procs, IpDevice ip, SrvDevice srv, CapDevice cap, IPipeHost? pipeHost)
    : IResourceDataOperations, IResourceOpenStatOperations, IResourceWStatOperations
{
    // Each kernel device by its provider, found the first time one is asked for, when the process's
    // own devices are made. Calls racing to make it each may, and one's is kept: no lock is held
    // while it is made, as one a task waits on there would stall every task waiting behind it.
    private readonly Lazy<Dictionary<string, IResourceDataOperations>> byProvider = new(
        () => Build(caller, pipes, slash, mounts, streams, procs, ip, srv, cap, pipeHost),
        LazyThreadSafetyMode.PublicationOnly);

    public async ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
        => await Device(directory).WalkAsync(directory, name, cancellationToken);

    public async ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
        => await Device(directory).ReadDirectoryAsync(directory, cancellationToken);

    public async ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
        => await Device(directory).CreateAsync(directory, name, directoryEntry, cancellationToken);

    public async ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Device(resource).OpenAsync(resource, mode, context, cancellationToken);

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken)
        => await Device(openHandle.Resource).ReadAsync(openHandle, offset, count, cancellationToken);

    public async ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Device(openHandle.Resource).WriteAsync(openHandle, offset, data, context, cancellationToken);

    public async ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
        => await Device(resource).StatAsync(resource, cancellationToken);

    public async ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Device(directory).CreateAndOpenAsync(directory, name, permissions, mode, context, cancellationToken);

    public async ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Device(openHandle.Resource).ClunkAsync(openHandle, context, cancellationToken);

    public async ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Device(resource).RemoveAsync(resource, openHandle, context, cancellationToken);

    // A device without its own open-file stat reports the file the descriptor names.
    public async ValueTask<ResourceStat> StatOpenAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
        => Device(handle.Resource) is IResourceOpenStatOperations opened
            ? await opened.StatOpenAsync(handle, cancellationToken)
            : await Device(handle.Resource).StatAsync(handle.Resource, cancellationToken);

    public async ValueTask<uint> WStatAsync(ResourceHandle resource, ResourceWStat stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Updates(resource).WStatAsync(resource, stat, context, cancellationToken);

    public async ValueTask<uint> WStatOpenAsync(ResourceOpenHandle handle, ResourceWStat stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => await Updates(handle.Resource).WStatOpenAsync(handle, stat, context, cancellationToken);

    // The kernel's device of the provider, the process's environment, or else the store's files.
    internal IResourceDataOperations Device(ResourceHandle handle)
    {
        if (byProvider.Value.TryGetValue(handle.Identity.Provider, out IResourceDataOperations? device))
        {
            return device;
        }

        if (caller.HostDevice(handle.Identity.Provider) is { } own)
        {
            return own;
        }

        // Stryker disable once Conditional : Build adds caller.Environment.Provider to byProvider below, so no handle reaches this fallback through that provider; every other provider falls to files in both branches
        return handle.Identity.Provider == caller.Environment.Provider ? caller.Environment : files;
    }

    // Whether one of the kernel's own devices serves a provider, so a process with the group's
    // namespace keeps that device in this activation. The environment a rfork may have replaced
    // is still the process's own provider.
    internal bool Handles(string provider)
        => byProvider.Value.ContainsKey(provider) || provider == caller.Environment.Provider || caller.HostDevice(provider) is not null;

    private static Dictionary<string, IResourceDataOperations> Build(
        Process caller,
        PipeDevice pipes,
        RootDevice slash,
        MountDevice mounts,
        StreamDevice streams,
        ProcDevice procs,
        IpDevice ip,
        SrvDevice srv,
        CapDevice cap,
        IPipeHost? pipeHost)
    {
        var map = new Dictionary<string, IResourceDataOperations>
        {
            [PipeDevice.Provider] = pipes,
            [RootDevice.Provider] = slash,
            [MountDevice.Provider] = mounts,
            [StreamDevice.Provider] = streams,
            [ProcDevice.Provider] = procs,
            [IpDevice.Provider] = ip,
            [SrvDevice.Provider] = srv,
            [CapDevice.Provider] = cap,
            [DupDevice.Provider] = caller.Dup,
            [ConsDevice.Provider] = caller.Cons,
        };
        if (pipeHost is not null)
        {
            map[pipeHost.Provider] = pipeHost.Operations;
        }

        return map;
    }

    // devwstat: a device that does not change entries refuses with Eperm.
    private IResourceWStatOperations Updates(ResourceHandle resource)
        => Device(resource) as IResourceWStatOperations ?? throw new ResourceWStatRejectedException(Errors.Permission);
}
