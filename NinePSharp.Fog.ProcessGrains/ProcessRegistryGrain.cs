using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over the durable process registry.</summary>
[Reentrant]
public sealed class ProcessRegistryGrain : Grain, IProcessRegistryGrain
{
    private readonly IPersistentState<ProcessRegistryState> state;
    private readonly IProcessFailureNotifier notifier;

    /// <summary>Creates the registry over its durable state.</summary>
    public ProcessRegistryGrain(
        [PersistentState("process-registry")] IPersistentState<ProcessRegistryState> state,
        IProcessFailureNotifier notifier)
    {
        this.state = state;
        this.notifier = notifier;
    }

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
    public Task<ProcessRecordModel?> GetAsync(long pid)
        => Task.FromResult(state.State.Processes.GetValueOrDefault(pid));

    /// <inheritdoc/>
    public Task<PendingDeliveryModel[]> PendingAsync()
        => Task.FromResult(state.State.Pending.ToArray());

    /// <inheritdoc/>
    public async Task FailSiloAsync(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        ProcessRecordModel[] dead = state.State.Processes.Values
            .Where(record => string.Equals(record.HostSilo, silo, StringComparison.Ordinal) && !Terminal(record.Phase))
            .ToArray();
        await FailAsync(dead);
    }

    /// <inheritdoc/>
    public async Task FailAffinityAsync(string[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var deadKeys = keys.Where(key => !string.IsNullOrWhiteSpace(key)).ToHashSet(StringComparer.Ordinal);
        ProcessRecordModel[] dead = deadKeys.Count == 0
            ? []
            : state.State.Processes.Values
                .Where(record => !Terminal(record.Phase)
                    && record.Affinity is not null
                    && deadKeys.Contains(record.Affinity))
                .ToArray();
        await FailAsync(dead);
    }

    /// <summary>Retries recorded deliveries and reparents; a failure stays pending.</summary>
    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        RegisterTimer(_ => DrainAsync(CancellationToken.None), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        return Task.CompletedTask;
    }

    private static bool Terminal(ProcessPhase phase)
        => phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed;

    private static FogWaitmsgModel Message(ProcessRecordModel record)
        => new()
        {
            Pid = record.Pid,
            Message = record.Text.Length == 0
                ? $"{record.Pid}: {FogProcessGrain.SiloLostStatus}"
                : $"{record.Text} {record.Pid}: {FogProcessGrain.SiloLostStatus}",
        };

    private async Task FailAsync(ProcessRecordModel[] dead)
    {
        if (dead.Length == 0)
        {
            await DrainAsync(CancellationToken.None);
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
                await Grain(record.Pid).FailFromSiloAsync(record.Epoch);
            }
            catch (Exception)
            {
                // The registry record, pending delivery and terminal phase are still durable;
                // a grain that cannot be reached now must not abort the other dead records.
            }

            record.Phase = ProcessPhase.Failed;
            record.TerminalStatus = FogProcessGrain.SiloLostStatus;
            long target = parentAlive ? record.ParentPid : record.ParentPid > 0 ? -1 : 0;
            if (target != 0)
            {
                state.State.Pending.Add(new PendingDeliveryModel { TargetPid = target, Message = Message(record) });
            }
        }

        // A child on a surviving silo whose parent died is an orphan: it is adopted by the
        // supervisor, not killed merely because the parent went away.
        foreach (ProcessRecordModel child in state.State.Processes.Values
            .Where(record => !deadIds.Contains(record.Pid) && !Terminal(record.Phase) && deadIds.Contains(record.ParentPid))
            .ToArray())
        {
            state.State.PendingReparents.Add(new PendingReparentModel { ChildPid = child.Pid });
            child.ParentPid = -1;
        }

        await state.WriteStateAsync();
        await DrainAsync(CancellationToken.None);
    }

    private async Task DrainAsync(CancellationToken cancellationToken)
    {
        bool changed = false;
        foreach (PendingDeliveryModel pending in state.State.Pending.ToArray())
        {
            try
            {
                await notifier.NotifyAsync(pending.TargetPid, pending.Message, cancellationToken);
                state.State.Pending.Remove(pending);
                changed = true;
            }
            catch (Exception)
            {
                // The delivery stays durable; the timer retries it.
            }
        }

        foreach (PendingReparentModel pending in state.State.PendingReparents.ToArray())
        {
            try
            {
                await Grain(pending.ChildPid).ReparentAsync(-1);
                await Supervisor().AdoptAsync(pending.ChildPid);
                state.State.PendingReparents.Remove(pending);
                changed = true;
            }
            catch (Exception)
            {
                // The reparent stays durable; the timer retries it.
            }
        }

        if (changed)
        {
            await state.WriteStateAsync(cancellationToken);
        }
    }

    private IFogProcessGrain Grain(long pid)
        => GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private ISupervisorGrain Supervisor() => GrainFactory.GetGrain<ISupervisorGrain>("init");
}
