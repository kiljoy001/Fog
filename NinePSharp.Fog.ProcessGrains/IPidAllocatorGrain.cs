using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The cluster-wide PID and note-group id allocator.</summary>
public interface IPidAllocatorGrain : IGrainWithStringKey
{
    /// <summary>Reserves one id.</summary>
    Task<long> ReserveAsync();
}
