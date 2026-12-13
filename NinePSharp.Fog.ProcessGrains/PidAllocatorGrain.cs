using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable PID allocator grain.</summary>
public sealed class PidAllocatorGrain : Grain, IPidAllocatorGrain
{
    private readonly IPersistentState<PidAllocatorState> state;

    /// <summary>Creates the allocator over its durable state.</summary>
    public PidAllocatorGrain([PersistentState("pid-allocator")] IPersistentState<PidAllocatorState> state)
        => this.state = state;

    /// <inheritdoc/>
    public async Task<long> ReserveAsync()
    {
        long id = state.State.Next;
        state.State.Next = id + 1;
        await state.WriteStateAsync();
        return id;
    }
}
