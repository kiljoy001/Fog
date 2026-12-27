#pragma warning disable SA1402 // The supervisor's state and its grain are one unit.
#pragma warning disable SA1649 // The file is named for the grain.
using System.Threading.Channels;
using Orleans;
using Orleans.Concurrency;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable adopted set and observed exit queue of the supervisor.</summary>
[GenerateSerializer]
public sealed class SupervisorState
{
    /// <summary>Gets or sets the adopted PIDs.</summary>
    [Id(0)]
    public List<long> Adopted { get; set; } = [];

    /// <summary>Gets or sets the terminal messages not yet waited for.</summary>
    [Id(1)]
    public List<FogWaitmsgModel> Waits { get; set; } = [];

    /// <summary>Gets or sets the child PIDs whose exit was already delivered.</summary>
    [Id(2)]
    public List<long> DeliveredPids { get; set; } = [];
}

/// <summary>The supervisor that receives an orphan's eventual exit.</summary>
[Reentrant]
public sealed class SupervisorGrain : Grain, ISupervisorGrain
{
    private readonly IPersistentState<SupervisorState> state;
    private readonly Channel<FogWaitmsgModel> waits = Channel.CreateUnbounded<FogWaitmsgModel>();

    /// <summary>Creates the supervisor over its durable state.</summary>
    public SupervisorGrain([PersistentState("supervisor")] IPersistentState<SupervisorState> state)
        => this.state = state;

    /// <inheritdoc/>
    public async Task AdoptAsync(long pid)
    {
        if (!state.State.Adopted.Contains(pid))
        {
            state.State.Adopted.Add(pid);
            await state.WriteStateAsync();
        }
    }

    /// <inheritdoc/>
    public async Task DeliverWaitAsync(FogWaitmsgModel message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (state.State.DeliveredPids.Contains(message.Pid))
        {
            return;
        }

        state.State.DeliveredPids.Add(message.Pid);
        state.State.Waits.Add(message);
        waits.Writer.TryWrite(message);
        await state.WriteStateAsync();
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> WaitAsync(CancellationToken cancellationToken)
    {
        FogWaitmsgModel message = await waits.Reader.ReadAsync(cancellationToken);
        state.State.Waits.Remove(message);

        // The message is taken now, whether or not the caller still waits.
        await state.WriteStateAsync(CancellationToken.None);
        return message;
    }

    /// <inheritdoc/>
    public Task<long[]> AdoptedAsync() => Task.FromResult(state.State.Adopted.ToArray());

    /// <summary>Puts the messages an earlier activation was not asked for back in line.</summary>
    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        foreach (FogWaitmsgModel message in state.State.Waits)
        {
            waits.Writer.TryWrite(message);
        }

        return Task.CompletedTask;
    }
}
