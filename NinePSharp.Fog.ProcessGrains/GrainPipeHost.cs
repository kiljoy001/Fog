using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Creates pipes whose two ends are descriptors on one pipe grain.</summary>
public sealed class GrainPipeHost : IPipeHost
{
    private readonly IGrainFactory grains;
    private readonly GrainPipeDevice device;

    /// <summary>Creates the host over the cluster's pipe grains.</summary>
    public GrainPipeHost(IGrainFactory grains)
    {
        this.grains = grains ?? throw new ArgumentNullException(nameof(grains));
        device = new GrainPipeDevice(grains);
    }

    /// <inheritdoc/>
    public string Provider => GrainPipeDevice.Provider;

    /// <inheritdoc/>
    public IResourceDataOperations Operations => device;

    /// <inheritdoc/>
    public ValueTask<(ResourceOpenHandle Read, ResourceOpenHandle Write)> CreateAsync(CancellationToken cancellationToken)
    {
        string id = Guid.NewGuid().ToString();
        return ValueTask.FromResult((Reader(id), Writer(id)));
    }

    /// <inheritdoc/>
    public ValueTask<ResourceOpenHandle> CreateReaderAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Reader(Guid.NewGuid().ToString()));

    /// <inheritdoc/>
    public async ValueTask CloseAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
        => await grains.GetGrain<IPipeGrain>(handle.Resource.Identity.Device).HangupAsync();

    private static ResourceOpenHandle Reader(string id)
        => new(
            new ResourceHandle(new ResourceIdentity(GrainPipeDevice.Provider, id, 0), QidType.QTFILE),
            id,
            NinePConstants.ORDWR,
            0);

    private static ResourceOpenHandle Writer(string id)
        => new(
            new ResourceHandle(new ResourceIdentity(GrainPipeDevice.Provider, id, 1), QidType.QTFILE),
            id,
            NinePConstants.ORDWR,
            0);
}
