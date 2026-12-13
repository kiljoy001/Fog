using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable state of the cluster PID allocator.</summary>
[GenerateSerializer]
public sealed class PidAllocatorState
{
    /// <summary>Gets or sets the next id to reserve.</summary>
    [Id(0)]
    public long Next { get; set; } = 1;

    /// <summary>Gets or sets the state format version.</summary>
    [Id(1)]
    public int StateVersion { get; set; } = 1;
}
