#pragma warning disable SA1402 // The sink interface and its registry adapter are one seam.
#pragma warning disable SA1649 // The seam is named for the interface.
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Carries one dead silo to the registry; the watcher may retry it.</summary>
public interface ISiloFailureSink
{
    /// <summary>Fails the processes recorded on one silo.</summary>
    Task FailSiloAsync(string silo);
}

/// <summary>The production sink over the process registry grain.</summary>
public sealed class RegistrySiloFailureSink(IGrainFactory grains) : ISiloFailureSink
{
    /// <inheritdoc/>
    public Task FailSiloAsync(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        return grains.GetGrain<IProcessRegistryGrain>("processes").FailSiloAsync(silo);
    }
}
