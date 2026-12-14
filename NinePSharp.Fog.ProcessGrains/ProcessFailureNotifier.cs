#pragma warning disable SA1402 // The notifier interface and its production adapter are one seam.
#pragma warning disable SA1649 // The seam is named for the interface.
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Delivers a silo failure to the parent, or to the supervisor for an orphan.</summary>
public interface IProcessFailureNotifier
{
    /// <summary>Notifies one target; <c>-1</c> is the supervisor.</summary>
    Task NotifyAsync(long targetPid, FogWaitmsgModel message, CancellationToken cancellationToken = default);
}

/// <summary>The production notifier, over the process and supervisor grains.</summary>
public sealed class ParentFailureNotifier(IGrainFactory grains) : IProcessFailureNotifier
{
    /// <inheritdoc/>
    public Task NotifyAsync(long targetPid, FogWaitmsgModel message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return targetPid == -1
            ? grains.GetGrain<ISupervisorGrain>("init").DeliverWaitAsync(message)
            : grains.GetGrain<IFogProcessGrain>(targetPid.ToString(System.Globalization.CultureInfo.InvariantCulture)).DeliverWaitAsync(message);
    }
}
