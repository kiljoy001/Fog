namespace NinePSharp.Fog.Kernel;

/// <summary>A request to create one process at the rfork boundary.</summary>
/// <param name="ParentPid">The parent's PID, or zero for init.</param>
/// <param name="Flags">The rfork flags that decide what the child shares.</param>
/// <param name="User">The user the child runs as.</param>
/// <param name="Text">The child's program text.</param>
/// <param name="Groups">The groups the child joins.</param>
/// <param name="Affinity">The machine-bound resource key, or null for none.</param>
public sealed record ProcessSpawnRequest(
    long ParentPid,
    RforkFlags Flags,
    string User,
    string Text,
    ProcessGroupIds Groups,
    string? Affinity = null);
