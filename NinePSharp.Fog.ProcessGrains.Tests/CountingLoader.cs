using System.Collections.Concurrent;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Counts every loader offer in one cluster, so a test can prove a process was not re-exec'd.</summary>
public sealed class CountingLoader
{
    private static readonly ConcurrentDictionary<string, CountingLoader> Clusters = new(StringComparer.Ordinal);

    private readonly TaskCompletionSource offered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource let = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int calls;

    private CountingLoader()
    {
    }

    /// <summary>Gets the number of loader offers since the last reset.</summary>
    public int Calls => Volatile.Read(ref calls);

    /// <summary>Gets the loader every silo of one cluster shares.</summary>
    public static CountingLoader For(string clusterId) => Clusters.GetOrAdd(clusterId, _ => new CountingLoader());

    /// <summary>Resets the count.</summary>
    public void Reset() => Interlocked.Exchange(ref calls, 0);

    /// <summary>Waits until an image named held is offered, which stays there until released.</summary>
    public Task WaitForHeldAsync() => offered.Task;

    /// <summary>Lets the held image go on to the next loader.</summary>
    public void ReleaseHeld() => let.TrySetResult();

    /// <summary>Counts one offer and leaves the image to the next loader.</summary>
    public async ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        if (path.StartsWith("/tmp/held-", StringComparison.Ordinal))
        {
            offered.TrySetResult();
            await let.Task;
        }

        return null;
    }
}
