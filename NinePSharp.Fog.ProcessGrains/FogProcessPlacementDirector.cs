using Orleans.Runtime;
using Orleans.Runtime.Placement;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Places a process grain on the hinted silo when one is given and compatible.</summary>
public sealed class FogProcessPlacementDirector : IPlacementDirector
{
    /// <inheritdoc/>
    public Task<SiloAddress> OnAddActivation(PlacementStrategy strategy, PlacementTarget target, IPlacementContext context)
    {
        SiloAddress[] compatible = context.GetCompatibleSilos(target);
        SiloAddress? hinted = GetPlacementHint(target.RequestContextData, compatible);
        return Task.FromResult(hinted ?? compatible[0]);
    }

    /// <inheritdoc/>
    public SiloAddress? GetPlacementHint(Dictionary<string, object> requestContextData, SiloAddress[] compatibleSilos)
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
