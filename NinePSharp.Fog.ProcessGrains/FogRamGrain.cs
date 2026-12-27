using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Placement;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>
/// The kernel's ramfs served by a grain, on the silo of the process that first uses it. It stays
/// active while it holds files. A file's qid path carries the activation's number, so a handle
/// left from an activation that is gone is refused rather than naming another file.
/// </summary>
[PreferLocalPlacement]
public sealed class FogRamGrain : Grain, IFogRamGrain
{
    private const string Owner = "fog";
    private readonly ulong activation = (ulong)Random.Shared.Next(1, int.MaxValue) << 32;
    private RamFs? files;

    private RamFs Files => files ??= new RamFs(FogRam.Provider, this.GetPrimaryKeyString(), Owner);

    /// <inheritdoc/>
    public Task<ResourceHandleModel?> GetParentAsync(ResourceHandleModel resource)
        => Task.FromResult(Files.Parent(Inner(resource)) is { } parent ? Outer(parent) : null);

    /// <inheritdoc/>
    public async Task<ResourceHandleModel?> WalkAsync(ResourceHandleModel directory, string name)
        => await Files.WalkAsync(Inner(directory), name, default) is { } found ? Outer(found) : null;

    /// <inheritdoc/>
    public async Task<ResourceDirectoryEntryModel[]> ReadDirectoryAsync(ResourceHandleModel directory)
        => [.. (await Files.ReadDirectoryAsync(Inner(directory), default)).Select(entry => new ResourceDirectoryEntryModel(entry.Name, Outer(entry.Handle)))];

    /// <inheritdoc/>
    public async Task<ResourceHandleModel> CreateAsync(ResourceHandleModel directory, string name, bool directoryEntry)
    {
        ResourceHandle created = await Files.CreateAsync(Inner(directory), name, directoryEntry, default);
        Hold();
        return Outer(created);
    }

    /// <inheritdoc/>
    public async Task<ResourceOpenHandleModel> OpenAsync(ResourceHandleModel resource, byte mode, ResourceOperationContextModel context)
        => Outer(await Files.OpenAsync(Inner(resource), mode, context.ToDomain(), default));

    /// <inheritdoc/>
    public async Task<byte[]> ReadAsync(ResourceOpenHandleModel openHandle, ulong offset, uint count)
        => (await Files.ReadAsync(Inner(openHandle), offset, count, default)).ToArray();

    /// <inheritdoc/>
    public async Task<uint> WriteAsync(ResourceOpenHandleModel openHandle, ulong offset, byte[] data, ResourceOperationContextModel context)
        => await Files.WriteAsync(Inner(openHandle), offset, data, context.ToDomain(), default);

    /// <inheritdoc/>
    public async Task<ResourceStatModel> StatAsync(ResourceHandleModel resource)
    {
        ResourceStat stat = await Files.StatAsync(Inner(resource), default);
        return stat.ToModel() with { Resource = Outer(stat.Resource) };
    }

    /// <inheritdoc/>
    public Task<ResourceStatModel> StatOpenAsync(ResourceOpenHandleModel handle) => StatAsync(handle.Resource);

    /// <inheritdoc/>
    public async Task<uint> WStatAsync(ResourceHandleModel resource, ResourceWStatModel stat, ResourceOperationContextModel context)
    {
        try
        {
            return await Files.WStatAsync(Inner(resource), stat.ToDomain(), context.ToDomain(), default);
        }
        catch (ResourceWStatRejectedException rejected)
        {
            throw new ResourceWStatRejectedGrainException(rejected.Message);
        }
    }

    /// <inheritdoc/>
    public Task<uint> WStatOpenAsync(ResourceOpenHandleModel handle, ResourceWStatModel stat, ResourceOperationContextModel context)
        => WStatAsync(handle.Resource, stat, context);

    /// <inheritdoc/>
    public async Task<ResourceOpenHandleModel> CreateAndOpenAsync(
        ResourceHandleModel directory,
        string name,
        uint permissions,
        byte mode,
        ResourceOperationContextModel context)
    {
        try
        {
            ResourceOpenHandle created = await Files.CreateAndOpenAsync(Inner(directory), name, permissions, mode, context.ToDomain(), default);
            Hold();
            return Outer(created);
        }
        catch (ResourceCreateRejectedException rejected)
        {
            throw new ResourceCreateRejectedGrainException(rejected.Message);
        }
    }

    /// <inheritdoc/>
    public async Task ClunkAsync(ResourceOpenHandleModel openHandle, ResourceOperationContextModel context)
    {
        await Files.ClunkAsync(Inner(openHandle), context.ToDomain(), default);
        Hold();
    }

    /// <inheritdoc/>
    public async Task RemoveAsync(ResourceHandleModel resource, ResourceOpenHandleModel? openHandle, ResourceOperationContextModel context)
    {
        await Files.RemoveAsync(Inner(resource), null, context.ToDomain(), default);
        Hold();
    }

    // Orleans would collect an idle grain, and its files with it: not while it has any.
    private void Hold() => DelayDeactivation(Files.IsEmpty ? TimeSpan.MinValue : TimeSpan.MaxValue);

    private ResourceHandle Inner(ResourceHandleModel model)
    {
        ulong path = model.Identity.Path;
        if (path != 0 && (path & ~(ulong)uint.MaxValue) != activation)
        {
            throw new IOException(Errors.Shutdown);
        }

        return (model with { Identity = model.Identity with { Path = path & uint.MaxValue } }).ToDomain();
    }

    private ResourceOpenHandle Inner(ResourceOpenHandleModel model) => (model with { Resource = Inner(model.Resource).ToModel() }).ToDomain();

    private ResourceHandleModel Outer(ResourceHandle handle)
    {
        ResourceHandleModel model = handle.ToModel();
        ulong path = model.Identity.Path;
        return path == 0 ? model : model with { Identity = model.Identity with { Path = activation | path } };
    }

    private ResourceOpenHandleModel Outer(ResourceOpenHandle handle) => handle.ToModel() with { Resource = Outer(handle.Resource) };
}
