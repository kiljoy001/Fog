using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>
/// A three-silo in-process TestCluster for the Stage 5 placement, spawn, exec, wait, kill and
/// shared-namespace scenarios. The red scaffold starts no silos; the green implementation owns the
/// real TestingHost cluster.
/// </summary>
public sealed class FogProcessCluster
{
    /// <summary>Starts the three in-process silos.</summary>
    public static Task<FogProcessCluster> StartAsync()
        => throw new NotImplementedException();

    /// <summary>Spawns a child and forces its grain onto the named silo.</summary>
    public Task<long> SpawnAsync(long parentPid, RforkFlags flags, TestSilo silo)
        => throw new NotImplementedException();

    /// <summary>Runs an exec image on a child grain.</summary>
    public Task ExecAsync(long pid, string path, string[] argv)
        => throw new NotImplementedException();

    /// <summary>Waits for one child of the parent.</summary>
    public Task<Waitmsg> WaitAsync(long parentPid)
        => throw new NotImplementedException();

    /// <summary>Kills a child and returns its terminal message.</summary>
    public Task<Waitmsg> KillAsync(long pid)
        => throw new NotImplementedException();

    /// <summary>Binds a shared resource into the process's namespace group.</summary>
    public Task BindAsync(long pid, string name, string old)
        => throw new NotImplementedException();

    /// <summary>Reads a file through the process's namespace group.</summary>
    public Task<string> ReadAsync(long pid, string path)
        => throw new NotImplementedException();

    /// <summary>Gets the silo the process grain is active on.</summary>
    public TestSilo SiloOf(long pid)
        => throw new NotImplementedException();

    /// <summary>Stops every silo.</summary>
    public Task StopAsync()
        => throw new NotImplementedException();
}
