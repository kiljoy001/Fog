#pragma warning disable SA1649 // The process-host contract keeps its original seam file name.

namespace NinePSharp.Fog.Kernel;

/// <summary>
/// Where a process is spawned, forked, waited for and killed. The local kernel host is the default;
/// a grain host implements the same contract without adding Orleans types to the kernel.
/// </summary>
public interface IProcessHost
{
    /// <summary>Gets the exec loaders this host offers, in the order exec tries them.</summary>
    IReadOnlyList<ExecLoader> Loaders { get; }

    /// <summary>Creates a child at the rfork boundary and returns its PID.</summary>
    ValueTask<long> SpawnAsync(ProcessSpawnRequest request, CancellationToken cancellationToken = default);

    /// <summary>Creates a child that runs a managed body, which is not serializable.</summary>
    ValueTask<long> ForkAsync(Process parent, RforkFlags flags, Func<Process, Task> body, CancellationToken cancellationToken = default);

    /// <summary>Waits for one child of the parent and returns its terminal message.</summary>
    ValueTask<Waitmsg> WaitAsync(Process parent, CancellationToken cancellationToken = default);

    /// <summary>Posts a note, killing the target when the note is kill, and returns its terminal message.</summary>
    ValueTask<Waitmsg> KillAsync(Process target, string note, CancellationToken cancellationToken = default);

    /// <summary>Gets the groups the process joined.</summary>
    ProcessGroupIds GroupIds(Process process);

    /// <summary>Runs the loader chain for an image before exec commits.</summary>
    ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header, CancellationToken cancellationToken = default);
}
