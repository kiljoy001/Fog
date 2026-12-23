using Orleans;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Fails the first parent notification, then delegates to the production notifier.</summary>
public sealed class FaultOnceNotifier : IProcessFailureNotifier
{
    private static int remaining;
    private readonly ParentFailureNotifier inner;

    /// <summary>Creates the faulting notifier over the cluster's grains.</summary>
    public FaultOnceNotifier(IGrainFactory grains) => inner = new ParentFailureNotifier(grains);

    /// <summary>Arms one fault.</summary>
    public static void Reset() => Interlocked.Exchange(ref remaining, 1);

    /// <inheritdoc/>
    public Task NotifyAsync(long targetPid, FogWaitmsgModel message, CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref remaining, 0, 1) == 1)
        {
            throw new IOException("notify fault");
        }

        return inner.NotifyAsync(targetPid, message, cancellationToken);
    }
}
