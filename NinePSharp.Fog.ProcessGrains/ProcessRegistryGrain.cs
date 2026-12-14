using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over the durable process registry.</summary>
public sealed class ProcessRegistryGrain : Grain, IProcessRegistryGrain
{
    private readonly IPersistentState<ProcessRegistryState> state;

    /// <summary>Creates the registry over its durable state.</summary>
    public ProcessRegistryGrain([PersistentState("process-registry")] IPersistentState<ProcessRegistryState> state)
        => this.state = state;

    /// <inheritdoc/>
    public async Task RegisterAsync(ProcessRecordModel record)
    {
        ArgumentNullException.ThrowIfNull(record);
        state.State.Processes[record.Pid] = record;
        await state.WriteStateAsync();
    }

    /// <inheritdoc/>
    public async Task CompleteAsync(long pid, ProcessPhase phase, string? status)
    {
        if (state.State.Processes.TryGetValue(pid, out ProcessRecordModel? record))
        {
            record.Phase = phase;
            record.TerminalStatus = status;
        }

        await state.WriteStateAsync();
    }

    /// <inheritdoc/>
    public async Task FailSiloAsync(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        ProcessRecordModel[] dead = state.State.Processes.Values
            .Where(record => string.Equals(record.HostSilo, silo, StringComparison.Ordinal) && !Terminal(record.Phase))
            .ToArray();
        if (dead.Length == 0)
        {
            return;
        }

        var deadIds = dead.Select(record => record.Pid).ToHashSet();
        foreach (ProcessRecordModel record in dead)
        {
            bool parentAlive = record.ParentPid > 0
                && !deadIds.Contains(record.ParentPid)
                && state.State.Processes.TryGetValue(record.ParentPid, out ProcessRecordModel? parent)
                && !Terminal(parent.Phase);
            try
            {
                await Grain(record.Pid).FailFromSiloAsync(record.Epoch, parentAlive);
            }
            catch (Exception)
            {
            }

            record.Phase = ProcessPhase.Failed;
            record.TerminalStatus = FogProcessGrain.SiloLostStatus;
        }

        // A child on a surviving silo whose parent died is an orphan: it is adopted by the
        // supervisor, not killed merely because the parent went away.
        foreach (ProcessRecordModel child in state.State.Processes.Values
            .Where(record => !deadIds.Contains(record.Pid) && !Terminal(record.Phase) && deadIds.Contains(record.ParentPid))
            .ToArray())
        {
            try
            {
                await Grain(child.Pid).ReparentAsync(-1);
                await Supervisor().AdoptAsync(child.Pid);
                child.ParentPid = -1;
            }
            catch (Exception)
            {
            }
        }

        await state.WriteStateAsync();
    }

    private static bool Terminal(ProcessPhase phase)
        => phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed;

    private IFogProcessGrain Grain(long pid)
        => GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private ISupervisorGrain Supervisor() => GrainFactory.GetGrain<ISupervisorGrain>("init");
}
