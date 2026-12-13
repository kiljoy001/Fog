namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Allocates cluster-wide PIDs and note-group ids.</summary>
public sealed class PidAllocator
{
    private long next;

    /// <summary>Creates an allocator whose first id is the given value.</summary>
    public PidAllocator(long first = 1)
    {
        First = first;
        next = first - 1;
    }

    /// <summary>Gets the first id this allocator would give.</summary>
    public long First { get; }

    /// <summary>Reserves one id.</summary>
    public long Reserve() => Interlocked.Increment(ref next);
}
