namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable phase of one Fog process grain.</summary>
public enum ProcessPhase
{
    /// <summary>The PID is reserved and the child has not run.</summary>
    Spawned,

    /// <summary>The process has committed an exec image or a managed body and is running.</summary>
    Running,

    /// <summary>The process returned or exited normally.</summary>
    Exited,

    /// <summary>A kill or a terminating note ended the process.</summary>
    Killed,

    /// <summary>The process failed, its silo died, or its activation was deactivated while running.</summary>
    Failed,
}
