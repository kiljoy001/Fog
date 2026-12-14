#pragma warning disable SA1402 // The interface and its membership adapter are one seam.
#pragma warning disable SA1649 // The seam is named for the interface, not its adapter.
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The silo health the process grains observe, as a small adapter over membership.</summary>
public interface ISiloHealth
{
    /// <summary>Raised once when membership reports a silo dead.</summary>
    event Action<SiloAddress>? SiloDied;

    /// <summary>Gets whether membership currently reports the silo dead.</summary>
    bool IsDead(SiloAddress silo);
}

internal sealed class MembershipSiloHealth : ISiloHealth, ISiloStatusListener
{
    private readonly ISiloStatusOracle oracle;

    public MembershipSiloHealth(ISiloStatusOracle oracle)
    {
        this.oracle = oracle ?? throw new ArgumentNullException(nameof(oracle));
        oracle.SubscribeToSiloStatusEvents(this);
    }

    public event Action<SiloAddress>? SiloDied;

    public bool IsDead(SiloAddress silo) => oracle.GetApproximateSiloStatus(silo) == SiloStatus.Dead;

    public void SiloStatusChangeNotification(SiloAddress updatedSilo, SiloStatus status)
    {
        if (status == SiloStatus.Dead)
        {
            SiloDied?.Invoke(updatedSilo);
        }
    }
}
