using System.Collections.Concurrent;
using System.Globalization;

namespace NinePSharp.Fog.Kernel;

/// <summary>The in-process host, used by the local kernel until the grain host is selected.</summary>
public sealed class LocalProcessHost : IProcessHost
{
    private readonly FogKernel kernel;
    private readonly IReadOnlyList<ExecLoader> loaders;
    private readonly ConcurrentDictionary<long, ProcessGroupIds> groups = new();

    /// <summary>Creates the host for one local kernel.</summary>
    public LocalProcessHost(FogKernel kernel, IReadOnlyList<ExecLoader> loaders)
    {
        this.kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        this.loaders = loaders ?? throw new ArgumentNullException(nameof(loaders));
    }

    /// <summary>Gets the kernel this host belongs to.</summary>
    public FogKernel Kernel => kernel;

    /// <inheritdoc/>
    public IReadOnlyList<ExecLoader> Loaders => loaders;

    /// <inheritdoc/>
    public ValueTask<long> SpawnAsync(ProcessSpawnRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        long pid = kernel.Table.ReserveId();
        groups[pid] = request.Groups;
        Process child = kernel.ProcessFactory.Create(kernel, pid, request.ParentPid, request.Groups, request.User, request.Text);

        // Stryker disable once Equality, Negate : a parent pid of zero or less is never in the process table, so adopting it is the same as not
        if (request.ParentPid > 0)
        {
            kernel.Processes.GetValueOrDefault(request.ParentPid)?.Adopt(child.Pid);
        }

        return ValueTask.FromResult(child.Pid);
    }

    /// <inheritdoc/>
    public ValueTask<long> ForkAsync(Process parent, RforkFlags flags, Func<Process, Task> body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(body);
        cancellationToken.ThrowIfCancellationRequested();
        long pid = parent.Fork(flags, body);
        groups[pid] = GroupIds(parent);
        return ValueTask.FromResult(pid);
    }

    /// <inheritdoc/>
    public ValueTask<Waitmsg> WaitAsync(Process parent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return new ValueTask<Waitmsg>(parent.WaitAsync(cancellationToken));
    }

    /// <inheritdoc/>
    public async ValueTask<Waitmsg> KillAsync(Process target, string note, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        cancellationToken.ThrowIfCancellationRequested();
        target.PostNote(note);
        string status = await target.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        string message = status.Length == 0 ? string.Empty : $"{target.Text} {target.Pid}: {status}";
        return new Waitmsg(target.Pid, message);
    }

    /// <inheritdoc/>
    public ProcessGroupIds GroupIds(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return groups.TryGetValue(process.Pid, out ProcessGroupIds? found)
            ? found
            : DefaultGroups(process);
    }

    /// <inheritdoc/>
    public async ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(process);
        foreach (ExecLoader loader in loaders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await loader(process, path, header, cancellationToken).ConfigureAwait(false) is { } program)
            {
                return program;
            }
        }

        return null;
    }

    private static ProcessGroupIds DefaultGroups(Process process)
    {
        string pid = process.Pid.ToString(CultureInfo.InvariantCulture);
        return new ProcessGroupIds($"ns-{pid}", $"fd-{pid}", $"env-{pid}", process.NoteId);
    }
}
