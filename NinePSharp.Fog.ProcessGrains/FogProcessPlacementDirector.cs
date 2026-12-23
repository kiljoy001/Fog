using Orleans;
using Orleans.Runtime;
using Orleans.Runtime.Placement;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Places an affine process on its resource owner, or any process where the hint names.</summary>
public sealed class FogProcessPlacementDirector(IGrainFactory grains) : IPlacementDirector
{
    /// <summary>The request-context key that carries a machine-bound resource key to placement.</summary>
    public const string AffinityKeyContextKey = "fog-affinity-key";

    /// <inheritdoc/>
    public async Task<SiloAddress> OnAddActivation(PlacementStrategy strategy, PlacementTarget target, IPlacementContext context)
    {
        SiloAddress[] compatible = context.GetCompatibleSilos(target);
        if (target.RequestContextData is not null
            && target.RequestContextData.TryGetValue(AffinityKeyContextKey, out object? value)
            && value is string affinity
            && !string.IsNullOrWhiteSpace(affinity))
        {
            AffinityRecordModel? record = await grains.GetGrain<IAffinityRegistryGrain>("affinity").LookupAsync(affinity);
            if (record is null)
            {
                throw new OrleansException("sys: affinity not found");
            }

            if (!record.Alive)
            {
                throw new OrleansException("sys: affinity permission denied");
            }

            foreach (SiloAddress silo in compatible)
            {
                if (string.Equals(silo.ToString(), record.Silo, StringComparison.Ordinal))
                {
                    return silo;
                }
            }

            throw new OrleansException("sys: affinity unavailable");
        }

        SiloAddress? hinted = GetPlacementHint(target.RequestContextData, compatible);
        return hinted ?? compatible[0];
    }

    /// <inheritdoc/>
    public SiloAddress? GetPlacementHint(Dictionary<string, object>? requestContextData, SiloAddress[] compatibleSilos)
    {
        if (requestContextData is not null
            && requestContextData.TryGetValue(IPlacementDirector.PlacementHintKey, out object? value)
            && value is SiloAddress silo
            && compatibleSilos.Contains(silo))
        {
            return silo;
        }

        return null;
    }
}
