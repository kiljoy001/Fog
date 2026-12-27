using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>One Fog process, keyed by its PID.</summary>
public interface IFogProcessGrain : IGrainWithStringKey
{
    /// <summary>Reserves the PID and creates the process at the rfork boundary.</summary>
    Task<FogProcessState> SpawnAsync(FogProcessSpawnModel request);

    /// <summary>Commits an exec image by name.</summary>
    Task<FogProcessState> ExecAsync(string path, string[] argv);

    /// <summary>Waits for one child and returns its terminal message, however long the child runs.</summary>
    [ResponseTimeout(ProcessWait.Limit)]
    Task<FogWaitmsgModel> WaitAsync(CancellationToken cancellationToken);

    /// <summary>Posts a note, or kills the process when the note is kill.</summary>
    Task<FogWaitmsgModel> KillAsync(string note);

    /// <summary>Posts a note without killing the process.</summary>
    Task PostNoteAsync(string note);

    /// <summary>Gets the durable state.</summary>
    Task<FogProcessState> GetStateAsync();

    /// <summary>Gets a read-only status snapshot of this process.</summary>
    Task<FogProcessStatusModel> GetStatusAsync();

    /// <summary>Records a child this process will wait for.</summary>
    Task AdoptAsync(long childPid);

    /// <summary>Delivers one child's terminal message to this process.</summary>
    Task DeliverWaitAsync(FogWaitmsgModel message);

    /// <summary>Ends the process with a status and notifies its parent.</summary>
    Task ExitAsync(string status);

    /// <summary>Records a membership-driven silo failure for this activation epoch.</summary>
    Task FailFromSiloAsync(long epoch);

    /// <summary>Moves this process under a new parent, or <c>-1</c> for the supervisor.</summary>
    Task ReparentAsync(long parentPid);

    /// <summary>Gets the silo this activation is running on.</summary>
    Task<string> GetHostAsync();

    /// <summary>Starts an executable image on this activation's process and returns when it is running.</summary>
    Task<FogStartResultModel> StartAsync(string path, byte[] image, string[] argv);

    /// <summary>Reads the standard output the running program has written.</summary>
    Task<string> ReadStdoutAsync();

    /// <summary>Gets a value indicating whether the local run has ended.</summary>
    Task<bool> IsRunCompleteAsync();

    /// <summary>Opens a file in this process's namespace, reads it, and leaves the descriptor at fd.</summary>
    Task<bool> OpenAtAsync(string path, int bytes, int fd);

    /// <summary>Opens a directory in this process's namespace and leaves its descriptor at fd.</summary>
    Task<bool> OpenDirectoryAtAsync(string path, int fd);

    /// <summary>Reports whether this activation still has a kernel process entry.</summary>
    Task<bool> HasProcEntryAsync();

    /// <summary>Gets the notes waiting for a handler, including a secret process's activation-held notes.</summary>
    Task<string[]> PendingNotesAsync();

    /// <summary>Reports whether a path exists in this process's namespace.</summary>
    Task<bool> ExistsAsync(string path);
}
