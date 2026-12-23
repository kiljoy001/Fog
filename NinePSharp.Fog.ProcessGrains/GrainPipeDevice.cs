using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Serves descriptors whose bytes live in one pipe grain.</summary>
public sealed class GrainPipeDevice : IResourceDataOperations
{
    /// <summary>The resource provider name of a pipe grain's descriptors.</summary>
    public const string Provider = "grain-pipe";

    private readonly IGrainFactory grains;

    /// <summary>Creates a device over the cluster's pipe grains.</summary>
    public GrainPipeDevice(IGrainFactory grains)
        => this.grains = grains ?? throw new ArgumentNullException(nameof(grains));

    /// <inheritdoc/>
    public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult(new ResourceOpenHandle(resource, $"{context.OperationId.SessionId}/{context.OperationId.Sequence}", mode, 0));

    /// <inheritdoc/>
    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken)
    {
        IPipeGrain pipe = Pipe(openHandle);
        while (true)
        {
            byte[] data = await pipe.ReadAsync((int)count);
            if (data.Length > 0)
            {
                return data;
            }

            if ((await pipe.ReadinessAsync()).HungUp)
            {
                return ReadOnlyMemory<byte>.Empty;
            }

            // Stryker disable once Statement : this delay only paces the poll; a read returns the
            // same bytes with or without it, so its removal changes load, not results
            await Task.Delay(10, cancellationToken);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        await Pipe(openHandle).WriteAsync(data.ToArray());
        return (uint)data.Length;
    }

    /// <inheritdoc/>
    public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
    {
        // Stryker disable once all : a pipe's stat name and owner text are not part of the
        // contract; its type, mode and length are, and the WASM tests observe those
        return ValueTask.FromResult(new ResourceStat(resource, "pipe", 0b110_110_110, 0, 0, 0, "pipe", "pipe", "pipe"));
    }

    /// <inheritdoc/>
    public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    private IPipeGrain Pipe(ResourceOpenHandle handle) => grains.GetGrain<IPipeGrain>(handle.Resource.Identity.Device);
}
