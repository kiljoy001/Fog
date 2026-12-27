using System.Threading.Channels;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>
/// The process lifecycle independent of Orleans. The grain is a thin activation wrapper over this
/// type; every transition here is testable without a silo.
/// </summary>
public sealed class FogProcess
{
    private static readonly PidAllocator DefaultPids = new();
    private readonly object gate = new();
    private readonly Channel<FogWaitmsgModel> waits = Channel.CreateUnbounded<FogWaitmsgModel>();

    /// <summary>Creates the lifecycle around durable state, with the messages it holds still to be waited for.</summary>
    public FogProcess(FogProcessState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        State = state;
        foreach (FogWaitmsgModel message in state.Waits)
        {
            waits.Writer.TryWrite(message);
        }
    }

    /// <summary>Gets the durable state.</summary>
    public FogProcessState State { get; }

    /// <summary>Gets the PID.</summary>
    public long Pid => State.Pid;

    /// <summary>Gets the parent's PID.</summary>
    public long ParentPid => State.ParentPid;

    /// <summary>Gets the lifecycle phase.</summary>
    public ProcessPhase Phase => State.Phase;

    /// <summary>Gets the terminal status, or null while the process is live.</summary>
    public string? TerminalStatus => State.TerminalStatus;

    /// <summary>Gets a value indicating whether exec pinned this process to its host silo.</summary>
    public bool Pinned => State.Pinned;

    /// <summary>Gets the host silo recorded at exec.</summary>
    public string? HostSilo => State.HostSilo;

    /// <summary>Gets the program text.</summary>
    public string Text => State.Text;

    /// <summary>Gets the exec arguments.</summary>
    public IReadOnlyList<string> Argv => State.Argv;

    /// <summary>Gets the number of children not yet waited for.</summary>
    public long ChildCount => State.ChildCount;

    /// <summary>Gets the pre-exec descriptor count.</summary>
    public int DescriptorCount => State.DescriptorCount;

    /// <summary>Gets the notes waiting for a handler.</summary>
    public IReadOnlyList<string> PendingNotes => State.Notes;

    /// <summary>Gets the exec generation.</summary>
    public long ExecEpoch => State.ExecEpoch;

    /// <summary>Gets the program committed by the last successful exec, for the activation to run.</summary>
    public ProgramMain? PendingProgram { get; private set; }

    /// <summary>Gets the groups this process joined.</summary>
    public ProcessGroupIds Groups => new(
        State.NamespaceGroupId,
        State.DescriptorGroupId,
        State.EnvironmentGroupId,
        State.NoteGroupId);

    /// <summary>Reserves a PID and creates the process at the rfork boundary.</summary>
    public static FogProcess Spawn(ProcessSpawnRequest request)
        => Spawn(request, DefaultPids);

    /// <summary>Moves the phase forward, or refuses a move that would leave a terminal phase.</summary>
    public bool TryTransition(ProcessPhase next)
    {
        lock (gate)
        {
            if (Terminal(State.Phase))
            {
                return false;
            }

            bool allowed = (State.Phase, next) switch
            {
                (ProcessPhase.Spawned, ProcessPhase.Running) => true,
                (ProcessPhase.Running, ProcessPhase.Exited) => true,
                (ProcessPhase.Running, ProcessPhase.Killed) => true,
                (ProcessPhase.Running, ProcessPhase.Failed) => true,
                _ => false,
            };
            if (allowed)
            {
                State.Phase = next;
            }

            return allowed;
        }
    }

    /// <summary>Commits an exec image and starts it; a refused loader leaves the process unchanged.</summary>
    public async ValueTask<bool> ExecAsync(
        string path,
        IReadOnlyList<string> argv,
        Func<FogProcess, string, IReadOnlyList<string>, ValueTask<ProgramMain?>> load,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (Terminal(State.Phase))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ProgramMain? program = await load(this, path, argv);
        if (program is null)
        {
            return false;
        }

        if (!CommitExec(path, argv))
        {
            return false;
        }

        PendingProgram = program;
        return true;
    }

    /// <summary>Commits the image, arguments and exec generation without running the program.</summary>
    public bool CommitExec(string path, IReadOnlyList<string> argv)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(argv);
        if (argv.Count == 0)
        {
            throw new SyscallException("bad argument");
        }

        lock (gate)
        {
            if (Terminal(State.Phase))
            {
                return false;
            }

            State.Text = path[(path.LastIndexOf('/') + 1)..];
            State.Argv = [.. argv];
            State.ExecEpoch++;
            State.Phase = ProcessPhase.Running;
            return true;
        }
    }

    /// <summary>Records a child that this process will wait for.</summary>
    public void RegisterChild(long pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        lock (gate)
        {
            State.ChildCount++;
        }
    }

    /// <summary>Delivers one child's terminal message to the parent.</summary>
    public void Deliver(Waitmsg message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var kept = new FogWaitmsgModel { Pid = message.Pid, Message = message.Message };
        lock (gate)
        {
            // A secret process does not outlive its activation, so what it was told is not stored.
            if (!State.Secret)
            {
                State.Waits.Add(kept);
            }
        }

        waits.Writer.TryWrite(kept);
    }

    /// <summary>Waits for one child, or fails with no child when the count is zero.</summary>
    public async ValueTask<Waitmsg> WaitAsync(CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            if (State.ChildCount == 0)
            {
                throw new SyscallException("no child");
            }
        }

        FogWaitmsgModel message = await waits.Reader.ReadAsync(cancellationToken);
        lock (gate)
        {
            State.ChildCount--;
            State.Waits.Remove(message);
        }

        return new Waitmsg(message.Pid, message.Message);
    }

    /// <summary>Ends the process with its status, written once.</summary>
    public void Exit(string status)
    {
        lock (gate)
        {
            if (State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed)
            {
                return;
            }

            State.Phase = ProcessPhase.Exited;
            State.TerminalStatus = status ?? string.Empty;
        }
    }

    /// <summary>Ends the process as failed with an error status, written once.</summary>
    public void Fail(string status)
    {
        lock (gate)
        {
            if (State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed)
            {
                return;
            }

            State.Phase = ProcessPhase.Failed;
            State.TerminalStatus = status ?? string.Empty;
        }
    }

    /// <summary>Ends the process with the kill status.</summary>
    public void Kill()
    {
        lock (gate)
        {
            if (State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed)
            {
                return;
            }

            State.Phase = ProcessPhase.Killed;
            State.TerminalStatus = "kill";
        }
    }

    /// <summary>Posts a note to the process or its note group.</summary>
    public void PostNote(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        lock (gate)
        {
            if (State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed)
            {
                return;
            }

            if (note == "kill")
            {
                State.Phase = ProcessPhase.Killed;
                State.TerminalStatus = "kill";
                return;
            }

            State.Notes.Add(note);
        }
    }

    /// <summary>Pins the activation to the silo recorded at exec.</summary>
    public void Pin(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        lock (gate)
        {
            if (State.Phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed)
            {
                return;
            }

            State.Pinned = true;
            State.HostSilo = silo;
        }
    }

    /// <summary>Records that the runtime deactivated a running process; that is a failure.</summary>
    public void OnDeactivated()
    {
        lock (gate)
        {
            if (State.Phase == ProcessPhase.Running)
            {
                State.Phase = ProcessPhase.Failed;
                State.TerminalStatus = "sys: deactivated";
            }
        }
    }

    /// <summary>Whether the caller may wait on this process.</summary>
    public bool CanWait(long callerPid, string callerUser)
        => callerPid == State.ParentPid || callerUser == State.User;

    /// <summary>Whether the caller may kill this process.</summary>
    public bool CanKill(long callerPid, string callerUser)
        => callerPid == State.ParentPid || callerUser == State.User;

    private static FogProcess Spawn(ProcessSpawnRequest request, PidAllocator pids)
    {
        ArgumentNullException.ThrowIfNull(request);
        long pid = pids.Reserve();
        var state = new FogProcessState
        {
            Pid = pid,
            ParentPid = request.ParentPid,
            Phase = ProcessPhase.Spawned,
            User = request.User,
            Text = request.Text,
            NamespaceGroupId = request.Groups.NamespaceGroupId,
            DescriptorGroupId = request.Groups.DescriptorGroupId,
            EnvironmentGroupId = request.Groups.EnvironmentGroupId,
            NoteGroupId = request.Groups.NoteGroupId,
        };
        return new FogProcess(state);
    }

    private static bool Terminal(ProcessPhase phase)
        => phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed;
}
