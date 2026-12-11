namespace NinePSharp.Fog.Kernel;

/// <summary>The in-process factory, used when the kernel is not hosted in a grain.</summary>
public sealed class LocalProcessFactory : IProcessFactory
{
    /// <inheritdoc/>
    public Process Create(FogKernel kernel, long pid, long parentPid, ProcessGroupIds groups, string user, string text)
        => throw new NotImplementedException();
}
