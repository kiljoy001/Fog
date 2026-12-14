using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Counts every loader offer, so a test can prove a process was not re-exec'd.</summary>
public static class CountingLoader
{
    private static int calls;

    /// <summary>Gets the number of loader offers since the last reset.</summary>
    public static int Calls => Volatile.Read(ref calls);

    /// <summary>Resets the count.</summary>
    public static void Reset() => Interlocked.Exchange(ref calls, 0);

    /// <summary>Counts one offer and leaves the image to the next loader.</summary>
    public static ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        return ValueTask.FromResult<ProgramMain?>(null);
    }
}
