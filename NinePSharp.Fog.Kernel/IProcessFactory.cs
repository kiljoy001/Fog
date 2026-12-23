namespace NinePSharp.Fog.Kernel;

/// <summary>Builds the activation-local <see cref="Process"/> for a spawn.</summary>
public interface IProcessFactory
{
    /// <summary>Creates one process from the durable identity and its groups.</summary>
    Process Create(FogKernel kernel, long pid, long parentPid, ProcessGroupIds groups, string user, string text);
}
