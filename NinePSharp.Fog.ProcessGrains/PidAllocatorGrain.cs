using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable PID allocator grain.</summary>
public sealed class PidAllocatorGrain : Grain, IPidAllocatorGrain
{
    /// <inheritdoc/>
    public Task<long> ReserveAsync()
        => throw new NotImplementedException();
}
