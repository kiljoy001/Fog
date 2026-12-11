using NinePSharp.Fog.Kernel;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans activation wrapper over <see cref="FogProcess"/>.</summary>
public sealed class FogProcessGrain : Grain, IFogProcessGrain
{
    private readonly IPersistentState<FogProcessState> state;
    private FogProcess? process;

    /// <summary>Creates the grain over its durable process state.</summary>
    public FogProcessGrain([PersistentState("fog-process")] IPersistentState<FogProcessState> state)
        => this.state = state;

    private FogProcess Process => process ??= new FogProcess(state.State);

    /// <inheritdoc/>
    public async Task<FogProcessState> SpawnAsync(FogProcessSpawnModel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!long.TryParse(this.GetPrimaryKeyString(), out long pid) || pid <= 0)
        {
            throw new ArgumentException("a process grain is keyed by a positive PID", nameof(request));
        }

        if (state.State.Pid != 0)
        {
            throw new InvalidOperationException("the process has already been spawned");
        }

        state.State.Pid = pid;
        state.State.ParentPid = request.ParentPid;
        state.State.Phase = ProcessPhase.Spawned;
        state.State.TerminalStatus = null;
        state.State.Pinned = false;
        state.State.HostSilo = null;
        state.State.NamespaceGroupId = request.NamespaceGroupId;
        state.State.DescriptorGroupId = request.DescriptorGroupId;
        state.State.EnvironmentGroupId = request.EnvironmentGroupId;
        state.State.NoteGroupId = request.NoteGroupId;
        state.State.User = request.User;
        state.State.Text = request.Text;
        state.State.ExecEpoch = 0;
        state.State.ChildCount = 0;
        state.State.DescriptorCount = 0;
        state.State.StateVersion = 1;
        state.State.Argv = [];
        state.State.Notes = [];
        process = new FogProcess(state.State);
        await state.WriteStateAsync();
        return state.State;
    }

    /// <inheritdoc/>
    public async Task<FogProcessState> ExecAsync(string path, string[] argv)
    {
        RequireSpawned();
        if (Process.CommitExec(path, argv))
        {
            await state.WriteStateAsync();
        }

        return state.State;
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> WaitAsync()
    {
        RequireSpawned();
        Waitmsg message = await Process.WaitAsync();
        await state.WriteStateAsync();
        return new FogWaitmsgModel { Pid = message.Pid, Message = message.Message };
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> KillAsync(string note)
    {
        RequireSpawned();
        Process.PostNote(note);
        await state.WriteStateAsync();
        return new FogWaitmsgModel { Pid = state.State.Pid, Message = state.State.TerminalStatus ?? note };
    }

    /// <inheritdoc/>
    public async Task PostNoteAsync(string note)
    {
        RequireSpawned();
        Process.PostNote(note);
        await state.WriteStateAsync();
    }

    /// <inheritdoc/>
    public Task<FogProcessState> GetStateAsync()
        => Task.FromResult(state.State);

    /// <inheritdoc/>
    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        if (process is not null && process.Phase == ProcessPhase.Running)
        {
            process.OnDeactivated();
            await state.WriteStateAsync(cancellationToken);
        }

        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    private void RequireSpawned()
    {
        if (state.State.Pid == 0)
        {
            throw new InvalidOperationException("the process has not been spawned");
        }
    }
}
