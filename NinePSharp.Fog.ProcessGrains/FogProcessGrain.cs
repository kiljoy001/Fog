using System.Globalization;
using NinePSharp.Fog.Kernel;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans activation wrapper over <see cref="FogProcess"/>.</summary>
[FogProcessPlacement]
public sealed class FogProcessGrain : Grain, IFogProcessGrain
{
    private readonly IPersistentState<FogProcessState> state;
    private readonly IGrainContext context;
    private FogProcess? process;

    /// <summary>Creates the grain over its durable process state.</summary>
    public FogProcessGrain([PersistentState("fog-process")] IPersistentState<FogProcessState> state, IGrainContext context)
    {
        this.state = state;
        this.context = context;
    }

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
        if (request.ParentPid > 0)
        {
            await Parent(request.ParentPid).AdoptAsync(pid);
        }

        return state.State;
    }

    /// <inheritdoc/>
    public async Task<FogProcessState> ExecAsync(string path, string[] argv)
    {
        RequireSpawned();

        // Stryker disable all : a successful commit is written by ExitAsync or OnDeactivate before reactivation
        if (Process.CommitExec(path, argv))
        {
            await state.WriteStateAsync();
        }

        return state.State;
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> WaitAsync(CancellationToken cancellationToken)
    {
        RequireSpawned();
        Waitmsg message = await Process.WaitAsync(cancellationToken);
        await state.WriteStateAsync(cancellationToken);
        return new FogWaitmsgModel { Pid = message.Pid, Message = message.Message };
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> KillAsync(string note)
    {
        RequireSpawned();
        Process.PostNote(note);
        await state.WriteStateAsync();
        if (Terminal())
        {
            await NotifyParentAsync();
        }

        return new FogWaitmsgModel { Pid = state.State.Pid, Message = Message() };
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
    public async Task AdoptAsync(long childPid)
    {
        RequireSpawned();
        Process.RegisterChild(childPid);
        await state.WriteStateAsync();
    }

    /// <inheritdoc/>
    public Task DeliverWaitAsync(FogWaitmsgModel message)
    {
        RequireSpawned();
        Process.Deliver(new Waitmsg(message.Pid, message.Message));
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task ExitAsync(string status)
    {
        RequireSpawned();
        if (Terminal())
        {
            return;
        }

        Process.Exit(status);
        await state.WriteStateAsync();
        await NotifyParentAsync();
    }

    /// <inheritdoc/>
    public Task<string> GetHostAsync()

        // Stryker disable once String : a live activation always has a silo address
        => Task.FromResult(context.Address.SiloAddress?.ToString() ?? string.Empty);

    /// <inheritdoc/>
    public Task StartAsync(string path, byte[] image, string[] argv)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<string> ReadStdoutAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        if (process?.Phase == ProcessPhase.Running)
        {
            process.OnDeactivated();
            await state.WriteStateAsync(cancellationToken);
        }

        // Stryker disable once Statement : the base deactivation has no work of its own
        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    private IFogProcessGrain Parent(long parentPid)
        => GrainFactory.GetGrain<IFogProcessGrain>(parentPid.ToString(CultureInfo.InvariantCulture));

    private async Task NotifyParentAsync()
    {
        if (state.State.ParentPid <= 0)
        {
            return;
        }

        await Parent(state.State.ParentPid).DeliverWaitAsync(new FogWaitmsgModel
        {
            Pid = state.State.Pid,
            Message = Message(),
        });
    }

    private string Message()
    {
        string status = state.State.TerminalStatus ?? string.Empty;
        return status.Length == 0 ? string.Empty : $"{state.State.Text} {state.State.Pid}: {status}";
    }

    private bool Terminal()
        => state.State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed;

    private void RequireSpawned()
    {
        if (state.State.Pid == 0)
        {
            throw new InvalidOperationException("the process has not been spawned");
        }
    }
}
