using Orleans;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Fails the first registry call, then delegates to the production sink.</summary>
public sealed class FaultOnceSiloFailureSink : ISiloFailureSink
{
    private static long faultUntilTicks;
    private readonly RegistrySiloFailureSink inner;

    /// <summary>Creates the faulting sink over the cluster's grains.</summary>
    public FaultOnceSiloFailureSink(IGrainFactory grains) => inner = new RegistrySiloFailureSink(grains);

    /// <summary>Fails calls until the window ends.</summary>
    public static void Arm(TimeSpan duration)
        => Interlocked.Exchange(ref faultUntilTicks, DateTime.UtcNow.Add(duration).Ticks);

    /// <summary>Clears the fault window.</summary>
    public static void Reset() => Interlocked.Exchange(ref faultUntilTicks, 0);

    /// <inheritdoc/>
    public Task FailSiloAsync(string silo)
    {
        if (DateTime.UtcNow.Ticks < Interlocked.Read(ref faultUntilTicks))
        {
            throw new IOException("registry fault");
        }

        return inner.FailSiloAsync(silo);
    }
}
