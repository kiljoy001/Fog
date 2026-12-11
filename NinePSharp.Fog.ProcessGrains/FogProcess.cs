using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>
/// The process lifecycle independent of Orleans. The grain is a thin activation wrapper over this
/// type; every transition here is testable without a silo.
/// </summary>
public sealed class FogProcess
{
    /// <summary>Creates the lifecycle around durable state.</summary>
    public FogProcess(FogProcessState state)
        => State = state ?? throw new ArgumentNullException(nameof(state));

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

    /// <summary>Gets the groups this process joined.</summary>
    public ProcessGroupIds Groups => new(
        State.NamespaceGroupId,
        State.DescriptorGroupId,
        State.EnvironmentGroupId,
        State.NoteGroupId);

    /// <summary>Reserves a PID and creates the process at the rfork boundary.</summary>
    public static FogProcess Spawn(ProcessSpawnRequest request)
        => throw new NotImplementedException();

    /// <summary>Moves the phase forward, or refuses a move that would leave a terminal phase.</summary>
    public bool TryTransition(ProcessPhase next)
        => throw new NotImplementedException();

    /// <summary>Commits an exec image and starts it; a refused loader leaves the process unchanged.</summary>
    public ValueTask<bool> ExecAsync(
        string path,
        IReadOnlyList<string> argv,
        Func<FogProcess, string, IReadOnlyList<string>, ValueTask<ProgramMain?>> load,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    /// <summary>Records a child that this process will wait for.</summary>
    public void RegisterChild(long pid)
        => throw new NotImplementedException();

    /// <summary>Delivers one child's terminal message to the parent.</summary>
    public void Deliver(Waitmsg message)
        => throw new NotImplementedException();

    /// <summary>Waits for one child, or fails with no child when the count is zero.</summary>
    public ValueTask<Waitmsg> WaitAsync(CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    /// <summary>Ends the process with its status, written once.</summary>
    public void Exit(string status)
        => throw new NotImplementedException();

    /// <summary>Ends the process as failed with an error status, written once.</summary>
    public void Fail(string status)
        => throw new NotImplementedException();

    /// <summary>Ends the process with the kill status.</summary>
    public void Kill()
        => throw new NotImplementedException();

    /// <summary>Posts a note to the process or its note group.</summary>
    public void PostNote(string note)
        => throw new NotImplementedException();

    /// <summary>Pins the activation to the silo recorded at exec.</summary>
    public void Pin(string silo)
        => throw new NotImplementedException();

    /// <summary>Records that the runtime deactivated a running process; that is a failure.</summary>
    public void OnDeactivated()
        => throw new NotImplementedException();

    /// <summary>Whether the caller may wait on this process.</summary>
    public bool CanWait(long callerPid, string callerUser)
        => throw new NotImplementedException();

    /// <summary>Whether the caller may kill this process.</summary>
    public bool CanKill(long callerPid, string callerUser)
        => throw new NotImplementedException();
}
