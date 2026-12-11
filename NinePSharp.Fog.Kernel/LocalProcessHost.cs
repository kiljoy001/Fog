namespace NinePSharp.Fog.Kernel;

/// <summary>The in-process host, used by the local kernel until the grain host is selected.</summary>
public sealed class LocalProcessHost : IProcessHost
{
    private readonly FogKernel kernel;
    private readonly IReadOnlyList<ExecLoader> loaders;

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
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public ValueTask<long> ForkAsync(Process parent, RforkFlags flags, Func<Process, Task> body, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public ValueTask<Waitmsg> WaitAsync(Process parent, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public ValueTask<Waitmsg> KillAsync(Process target, string note, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public ProcessGroupIds GroupIds(Process process)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();
}
