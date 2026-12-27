using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans activation wrapper over one Fog process and its shared groups.</summary>
[Reentrant]
[FogProcessPlacement]
public sealed class FogProcessGrain : Grain, IFogProcessGrain
{
    /// <summary>The terminal status a process gets when the silo hosting it dies.</summary>
    public const string SiloLostStatus = "sys: silo lost";

    /// <summary>The exec error when a required machine-bound resource is unknown.</summary>
    public const string AffinityNotFoundStatus = "sys: affinity not found";

    /// <summary>The exec error when a required machine-bound resource's owner is dead.</summary>
    public const string AffinityDeniedStatus = "sys: affinity permission denied";

    /// <summary>The exec error when the activation is not on the resource owner.</summary>
    public const string AffinityWrongSiloStatus = "sys: affinity unavailable";

    /// <summary>The exec error when the resource was re-registered after this process spawned.</summary>
    public const string AffinityStaleStatus = "sys: affinity stale";

    private readonly IPersistentState<FogProcessState> state;
    private readonly IGrainContext context;
    private readonly IReadOnlyList<ExecLoader> loaders;
    private readonly IResourceOperations resources;
    private readonly ILogger<FogProcessGrain> logger;
    private readonly object stdoutGate = new();
    private readonly List<string> secretNotes = [];
    private FogProcess? process;
    private GrainPipeHost? pipeHost;
    private GrainDescriptorSink? descriptorSink;
    private Process? activation;
    private CancellationTokenSource? runCancellation;
    private Task? run;

    // Stryker disable once String : only read after StartAsync assigns the pipe it just made
    private string stdoutPipe = string.Empty;
    private string stdout = string.Empty;

    /// <summary>Creates the grain over its durable process state and the host's loader chain.</summary>
    public FogProcessGrain(
        [PersistentState("fog-process")] IPersistentState<FogProcessState> state,
        IGrainContext context,
        IEnumerable<ExecLoader> loaders,
        IResourceOperations resources,
        ILogger<FogProcessGrain> logger)
    {
        this.state = state;
        this.context = context;
        this.loaders = loaders.ToArray();
        this.resources = resources;
        this.logger = logger;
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

        string? affinity = await ResolveAffinityAsync(request);
        AffinityRecordModel? record = null;
        if (affinity is not null)
        {
            record = await RequireAffinityAsync(affinity);
            if (!string.Equals(record.Silo, Silo(), StringComparison.Ordinal))
            {
                throw new OrleansException(AffinityWrongSiloStatus);
            }
        }

        state.State.Pid = pid;
        state.State.ParentPid = request.ParentPid;
        state.State.Phase = ProcessPhase.Spawned;
        state.State.TerminalStatus = null;
        state.State.Pinned = request.Secret || affinity is not null;
        state.State.HostSilo = null;
        state.State.NamespaceGroupId = request.NamespaceGroupId;
        state.State.DescriptorGroupId = request.DescriptorGroupId;
        state.State.EnvironmentGroupId = request.EnvironmentGroupId;
        state.State.NoteGroupId = request.NoteGroupId;
        state.State.User = request.User;
        state.State.Text = request.Text;
        state.State.RootProvider = request.RootProvider;
        state.State.RootDevice = request.RootDevice;
        state.State.RootPath = request.RootPath;
        state.State.Secret = request.Secret;
        state.State.Affinity = affinity;
        state.State.AffinityEpoch = record?.Epoch ?? 0;
        state.State.ExecEpoch = 0;
        state.State.ChildCount = 0;
        state.State.DescriptorCount = 0;
        state.State.StateVersion = 3;
        state.State.Argv = [];
        state.State.Notes = [];
        process = new FogProcess(state.State);
        await ActivateAsync();
        await PersistAsync();
        await RegisterAsync();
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
        string? affinityError = await VerifyAffinityAsync();
        if (affinityError is not null)
        {
            throw new OrleansException(affinityError);
        }

        // Stryker disable all : a successful commit is written by ExitAsync or OnDeactivate before reactivation
        if (Process.CommitExec(path, argv))
        {
            CaptureSecret();
            await PersistAsync();
            await RegisterAsync();
        }

        return state.State;
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> WaitAsync(CancellationToken cancellationToken)
    {
        RequireSpawned();
        if (state.State.TerminalStatus == SiloLostStatus)
        {
            return new FogWaitmsgModel { Pid = state.State.Pid, Message = Message() };
        }

        Waitmsg message = await Process.WaitAsync(cancellationToken);
        await PersistAsync(cancellationToken);
        return new FogWaitmsgModel { Pid = message.Pid, Message = message.Message };
    }

    /// <inheritdoc/>
    public async Task<FogWaitmsgModel> KillAsync(string note)
    {
        RequireSpawned();
        if (Terminal())
        {
            return new FogWaitmsgModel { Pid = state.State.Pid, Message = Message() };
        }

        if (note == "kill" && runCancellation is not null && run is not null)
        {
            // Stryker disable once Statement : every loader ends its program on the cancelled token, so the
            // note only comes sooner to one that is waiting in a call
            activation?.Kill();
            runCancellation.Cancel();
            await run;
            return new FogWaitmsgModel { Pid = state.State.Pid, Message = Message() };
        }

        Process.PostNote(note);
        MoveSecretNotes();
        await PersistAsync();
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
        MoveSecretNotes();
        await PersistAsync();
    }

    /// <inheritdoc/>
    public Task<FogProcessState> GetStateAsync()
        => Task.FromResult(state.State);

    /// <inheritdoc/>
    public Task<FogProcessStatusModel> GetStatusAsync()
        => Task.FromResult(new FogProcessStatusModel
        {
            Pid = state.State.Pid,
            ParentPid = state.State.ParentPid,
            Phase = state.State.Phase,
            TerminalStatus = state.State.TerminalStatus,
            HostSilo = Silo(),
            ActivationId = context.ActivationId.ToString(),
            NamespaceGroupId = state.State.NamespaceGroupId,
            DescriptorGroupId = state.State.DescriptorGroupId,
            EnvironmentGroupId = state.State.EnvironmentGroupId,
            NoteGroupId = state.State.NoteGroupId,
            Affinity = state.State.Affinity,
        });

    /// <inheritdoc/>
    public async Task AdoptAsync(long childPid)
    {
        RequireSpawned();
        Process.RegisterChild(childPid);
        await PersistAsync();
    }

    /// <inheritdoc/>
    public async Task DeliverWaitAsync(FogWaitmsgModel message)
    {
        RequireSpawned();
        if (state.State.DeliveredWaitPids.Contains(message.Pid))
        {
            return;
        }

        state.State.DeliveredWaitPids.Add(message.Pid);
        Process.Deliver(new Waitmsg(message.Pid, message.Message));
        await PersistAsync();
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
        await PersistAsync();
        await CompleteAsync();
        await NotifyParentAsync();
    }

    /// <inheritdoc/>
    public async Task FailFromSiloAsync(long epoch)
    {
        RequireSpawned();
        if (Terminal() || state.State.ExecEpoch != epoch)
        {
            return;
        }

        Process.Fail(SiloLostStatus);
        await PersistAsync();
    }

    /// <inheritdoc/>
    public async Task ReparentAsync(long parentPid)
    {
        RequireSpawned();
        if (Terminal())
        {
            return;
        }

        state.State.ParentPid = parentPid;
        await PersistAsync();
    }

    /// <inheritdoc/>
    public Task<string> GetHostAsync()

        // Stryker disable once String : a live activation always has a silo address
        => Task.FromResult(context.Address.SiloAddress?.ToString() ?? string.Empty);

    /// <inheritdoc/>
    public async Task<FogStartResultModel> StartAsync(string path, byte[] image, string[] argv)
    {
        if (state.State.Pid == 0)
        {
            return new FogStartResultModel { Error = "the process has not been spawned" };
        }

        if (string.IsNullOrWhiteSpace(path) || image is null || argv is null)
        {
            return new FogStartResultModel { Error = "bad argument" };
        }

        if (run is not null)
        {
            return new FogStartResultModel { Error = "the process has already started" };
        }

        if (Terminal())
        {
            return new FogStartResultModel { Error = "the process has ended" };
        }

        if (activation is null)
        {
            return new FogStartResultModel { Error = "the process has not been activated" };
        }

        string? affinityError = await VerifyAffinityAsync();
        if (affinityError is not null)
        {
            return new FogStartResultModel { Error = affinityError };
        }

        string element = path[(path.LastIndexOf('/') + 1)..];
        string imagePath = $"/tmp/{element}-{state.State.Pid}";
        runCancellation = new CancellationTokenSource();
        ProgramMain? program;
        try
        {
            activation.ExecCancellation = runCancellation.Token;
            await SyncDescriptorsAsync();
            int fd = await activation.CreateAsync(imagePath, NinePConstants.OWRITE, 0b111_111_111);
            await activation.WriteAsync(fd, image);
            await activation.CloseAsync(fd);
            program = await activation.LoadProgramAsync(imagePath);
        }
        catch (SyscallException error)
        {
            return new FogStartResultModel { Error = error.Message };
        }
        finally
        {
            await DiscardAsync(imagePath);
        }

        if (program is null)
        {
            return new FogStartResultModel { Error = "exec header invalid" };
        }

        if (!Process.CommitExec(path, argv))
        {
            return new FogStartResultModel { Error = "the process has ended" };
        }

        CaptureSecret();

        // Stryker disable once Statement : a silo lost mid-exec must still find the committed exec;
        // the in-memory test cluster has no crash between this write and the run's own final write
        await PersistAsync();
        await RegisterAsync();

        // fd 0 reads the console end of a pipe with no writer, so a program reading input parks.
        int stdinRead = await activation.InstallPipeReaderAsync();
        await activation.RenumberAsync(stdinRead, 0);

        // fd 1 writes the grain pipe; the grain reads its queue by identity.
        (int outWrite, string readId) = await activation.InstallWritingPipeAsync();
        stdoutPipe = readId;
        await activation.RenumberAsync(outWrite, 1);

        run = RunProgramAsync(program, imagePath, argv, runCancellation.Token);
        return new FogStartResultModel { Started = true };
    }

    /// <inheritdoc/>
    public Task<string> ReadStdoutAsync()
    {
        lock (stdoutGate)
        {
            return Task.FromResult(stdout);
        }
    }

    /// <inheritdoc/>
    public Task<bool> IsRunCompleteAsync() => Task.FromResult(run?.IsCompleted ?? true);

    /// <inheritdoc/>
    public async Task<bool> OpenAtAsync(string path, int bytes, int fd)
    {
        RequireActivation();
        try
        {
            int opened = await activation!.OpenAsync(path, NinePConstants.OREAD);
            ReadOnlyMemory<byte> data = await activation.ReadAsync(opened, bytes);
            if (opened != fd)
            {
                await activation.DupAsync(opened, fd);
                await activation.CloseAsync(opened);
            }

            return data.Length == bytes;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> OpenDirectoryAtAsync(string path, int fd)
    {
        RequireActivation();
        try
        {
            int opened = await activation!.OpenAsync(path, NinePConstants.OREAD);
            var stat = await activation.FStatAsync(opened);
            if ((stat.Qid.Type & QidType.QTDIR) == 0)
            {
                await activation.CloseAsync(opened);
                return false;
            }

            if (opened != fd)
            {
                await activation.DupAsync(opened, fd);
                await activation.CloseAsync(opened);
            }

            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public Task<bool> HasProcEntryAsync() => Task.FromResult(activation?.HasProcEntry ?? false);

    /// <inheritdoc/>
    public Task<string[]> PendingNotesAsync()
        => Task.FromResult(state.State.Secret ? secretNotes.ToArray() : Process.PendingNotes.ToArray());

    /// <inheritdoc/>
    public async Task<bool> ExistsAsync(string path)
    {
        RequireActivation();
        try
        {
            await activation!.StatAsync(path);
            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        logger.LogInformation("fog process {Pid} deactivating: {Reason}", state.State.Pid, reason);

        // Stryker disable once Statement : deactivation tears the activation down before the run's
        // continuation can write, so this only stops the VM touching it afterwards, which the
        // in-memory cluster cannot observe
        runCancellation?.Cancel();
        if (process?.Phase == ProcessPhase.Running)
        {
            if (state.State.Secret)
            {
                process.Fail(SiloLostStatus);
                await PersistAsync(cancellationToken);
                await CompleteAsync();
                await NotifyParentAsync();
            }
            else
            {
                process.OnDeactivated();
                await PersistAsync(cancellationToken);
            }
        }

        // Stryker disable once Statement : the base deactivation has no work of its own
        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        if (state.State.Pid != 0 && state.State.Secret && !Terminal())
        {
            Process.Fail(SiloLostStatus);
            await PersistAsync(cancellationToken);
            await CompleteAsync();
            await NotifyParentAsync();
        }
        else if (state.State.Phase == ProcessPhase.Running)
        {
            // An activation that ends stores its run's end, so a run still stored as running was lost
            // with its machine. The registry tells the parent; its call to this grain may have failed.
            Process.Fail(SiloLostStatus);
            await PersistAsync(cancellationToken);
        }

        // Stryker disable once Statement : the base activation has no work of its own
        await base.OnActivateAsync(cancellationToken);
    }

    private async Task ActivateAsync()
    {
        var plane = new DistributedNamespaceDataPlane(
            state.State.NamespaceGroupId,
            new DistributedNamespaceOperations(GrainFactory, resources));
        var rootHandle = new ResourceHandle(
            new ResourceIdentity(state.State.RootProvider, state.State.RootDevice, state.State.RootPath),
            QidType.QTDIR);
        NamespaceChannel root = await plane.AttachAsync(rootHandle, CancellationToken.None);
        var group = new VProcessGroup(state.State.Pid, new MountTable());
        var descriptors = new DescriptorGroup();
        FogKernel kernel = FogKernel.InMemory(
            new Dictionary<string, ProgramMain>(),
            user: state.State.User,
            namespaceDataPlane: plane,
            descriptorSink: descriptorSink = new GrainDescriptorSink(GrainFactory, state.State.DescriptorGroupId),
            pipeHost: pipeHost = new GrainPipeHost(GrainFactory),
            loaders: [.. loaders]);

        // Stryker disable once all : the activation's Process has no parent object, so only a
        // proc(3) reader would see this parent id, and this stage does not serve /proc
        long? parentId = state.State.ParentPid > 0 ? state.State.ParentPid : null;
        var vprocess = new VProcess(
            state.State.Pid,
            parentId,
            group,
            root,
            root.Clone(),
            descriptors);
        activation = kernel.CreateProcess(vprocess, null, state.State.Text, state.State.User, state.State.NoteGroupId);
    }

    // The activation is a cache of the group's file descriptors: it is filled before any program
    // runs, so what a shared or inherited table holds is what the new program sees.
    private async Task SyncDescriptorsAsync()
    {
        foreach (DescriptorSlotInfo slot in await descriptorSink!.SnapshotAsync())
        {
            if (string.IsNullOrEmpty(slot.Path))
            {
                continue;
            }

            await activation!.ImportDescriptorAsync(slot.Number, slot.Path, slot.Mode, slot.Offset);
        }
    }

    // The loader has read the image whole, so its file goes, loaded or refused: /tmp may be held in
    // memory. There is none when it could not be made.
    private async Task DiscardAsync(string imagePath)
    {
        try
        {
            await activation!.RemoveAsync(imagePath);
        }
        catch (SyscallException)
        {
        }
    }

    private async Task RunProgramAsync(ProgramMain program, string imagePath, string[] argv, CancellationToken cancellationToken)
    {
        Process local = activation!;
        Task<string> output = ReadAllAsync(stdoutPipe);
        try
        {
            Task running = Task.Run(() => local.RunExecAsync(program, imagePath, argv));
            string status;
            try
            {
                status = await local.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Stryker disable once Statement : the VM ignores no kill it is sent, but only the
                // ordering of its last descriptor use against this cleanup is at stake here
                await running;
                throw;
            }
            finally
            {
                await local.CloseDescriptorsAsync();
            }

            await output;
            Process.Exit(status);
        }
        catch (Exception error) when (error is SyscallException or IOException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                Process.Kill();
            }
            else
            {
                Process.Fail("sys: " + error.Message);
            }
        }

        await PersistAsync();
        await CompleteAsync();
        await NotifyParentAsync();
    }

    private async Task PersistAsync(CancellationToken cancellationToken = default)
        => await state.WriteStateAsync(cancellationToken);

    private void CaptureSecret()
    {
        if (!state.State.Secret)
        {
            return;
        }

        state.State.Argv = [];

        // Stryker disable once Statement : each note is moved as it is posted, so none waits here
        MoveSecretNotes();
    }

    private void MoveSecretNotes()
    {
        if (!state.State.Secret || state.State.Notes.Count == 0)
        {
            return;
        }

        secretNotes.AddRange(state.State.Notes);
        state.State.Notes.Clear();
    }

    private async Task<string> ReadAllAsync(string pipeId)
    {
        var text = new StringBuilder();

        // Stryker disable once Block : a run always has the pipe StartAsync made it
        if (pipeId.Length == 0)
        {
            // Stryker disable once String : as the block it is in
            return string.Empty;
        }

        IPipeGrain pipe = GrainFactory.GetGrain<IPipeGrain>(pipeId);
        while (true)
        {
            ReadOnlyMemory<byte> data = await GrainPipeDevice.ReadAsync(pipe, 8192, CancellationToken.None);
            if (data.IsEmpty)
            {
                return text.ToString();
            }

            text.Append(Encoding.UTF8.GetString(data.Span));
            lock (stdoutGate)
            {
                stdout = text.ToString();
            }
        }
    }

    private IFogProcessGrain Parent(long parentPid)
        => GrainFactory.GetGrain<IFogProcessGrain>(parentPid.ToString(CultureInfo.InvariantCulture));

    // Stryker disable once String : a live activation always has a silo address
    private string Silo() => context.Address.SiloAddress?.ToString() ?? string.Empty;

    private IProcessRegistryGrain Registry() => GrainFactory.GetGrain<IProcessRegistryGrain>("processes");

    private IAffinityRegistryGrain AffinityRegistry() => GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity");

    private ISupervisorGrain Supervisor() => GrainFactory.GetGrain<ISupervisorGrain>("init");

    private async Task<string?> ResolveAffinityAsync(FogProcessSpawnModel request)
    {
        if (!string.IsNullOrWhiteSpace(request.Affinity))
        {
            return request.Affinity;
        }

        // Stryker disable once Equality : a parent of 0 is no process, and has no affinity to inherit
        if (request.ParentPid <= 0
            || (request.Flags & ((int)RforkFlags.Fdg | (int)RforkFlags.Cfdg)) != 0)
        {
            return null;
        }

        FogProcessState parent = await Parent(request.ParentPid).GetStateAsync();
        return parent.Affinity;
    }

    private async Task<AffinityRecordModel> RequireAffinityAsync(string key)
    {
        AffinityRecordModel? record = await AffinityRegistry().LookupAsync(key);
        if (record is null)
        {
            throw new OrleansException(AffinityNotFoundStatus);
        }

        if (!record.Alive)
        {
            throw new OrleansException(AffinityDeniedStatus);
        }

        return record;
    }

    private async Task<string?> VerifyAffinityAsync()
    {
        if (string.IsNullOrWhiteSpace(state.State.Affinity))
        {
            return null;
        }

        AffinityRecordModel? record = await AffinityRegistry().LookupAsync(state.State.Affinity);
        if (record is null)
        {
            return AffinityNotFoundStatus;
        }

        if (!record.Alive)
        {
            return AffinityDeniedStatus;
        }

        if (!string.Equals(record.Silo, Silo(), StringComparison.Ordinal))
        {
            return AffinityWrongSiloStatus;
        }

        return record.Epoch == state.State.AffinityEpoch ? null : AffinityStaleStatus;
    }

    private Task RegisterAsync()
        => Registry().RegisterAsync(new ProcessRecordModel
        {
            Pid = state.State.Pid,
            ParentPid = state.State.ParentPid,
            HostSilo = Silo(),
            Epoch = state.State.ExecEpoch,
            Phase = state.State.Phase,
            TerminalStatus = state.State.TerminalStatus,
            Text = state.State.Secret ? string.Empty : state.State.Text,
            Affinity = state.State.Affinity,
        });

    private Task CompleteAsync()
        => Registry().CompleteAsync(state.State.Pid, state.State.Phase, state.State.TerminalStatus);

    private Task NotifySupervisorAsync()
        => Supervisor().DeliverWaitAsync(new FogWaitmsgModel { Pid = state.State.Pid, Message = Message() });

    private async Task NotifyParentAsync()
    {
        if (state.State.ParentPid == -1)
        {
            await NotifySupervisorAsync();

            // Stryker disable once Statement : the check below returns for this parent too
            return;
        }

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

    private void RequireActivation()
    {
        RequireSpawned();
        if (activation is null)
        {
            throw new InvalidOperationException("the process has not been activated");
        }
    }
}
