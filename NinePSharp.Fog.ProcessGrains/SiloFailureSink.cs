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

/// <summary>The production sink over the process and affinity registry grains.</summary>
public sealed class RegistrySiloFailureSink(IGrainFactory grains) : ISiloFailureSink
{
    /// <inheritdoc/>
    public async Task FailSiloAsync(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        string[] keys = await grains.GetGrain<IAffinityRegistryGrain>("affinity").FailSiloAsync(silo);
        await grains.GetGrain<IProcessRegistryGrain>("processes").FailSiloAsync(silo);
        if (keys.Length > 0)
        {
            await grains.GetGrain<IProcessRegistryGrain>("processes").FailAffinityAsync(keys);
        }
    }
}
