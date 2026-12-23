#pragma warning disable SA1402 // The record model and the registry state are one durable unit.
#pragma warning disable SA1649 // The file is named for the registry state.
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>One durable registry record of a process and the activation epoch it ran in.</summary>
[GenerateSerializer]
public sealed class ProcessRecordModel
{
    /// <summary>Gets or sets the PID.</summary>
    [Id(0)]
    public long Pid { get; set; }

    /// <summary>Gets or sets the parent PID.</summary>
    [Id(1)]
    public long ParentPid { get; set; }

    /// <summary>Gets or sets the silo the activation was last recorded on.</summary>
    [Id(2)]
    public string HostSilo { get; set; } = string.Empty;

    /// <summary>Gets or sets the exec generation the record belongs to.</summary>
    [Id(3)]
    public long Epoch { get; set; }

    /// <summary>Gets or sets the lifecycle phase.</summary>
    [Id(4)]
    public ProcessPhase Phase { get; set; }

    /// <summary>Gets or sets the terminal status, if any.</summary>
    [Id(5)]
    public string? TerminalStatus { get; set; }

    /// <summary>Gets or sets the program text.</summary>
    [Id(6)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the machine-bound resource key, or null.</summary>
    [Id(7)]
    public string? Affinity { get; set; }
}

/// <summary>One failed delivery that must be retried. The target is a parent PID or -1 for the supervisor.</summary>
[GenerateSerializer]
public sealed class PendingDeliveryModel
{
    /// <summary>Gets or sets the parent PID or -1 for the supervisor.</summary>
    [Id(0)]
    public long TargetPid { get; set; }

    /// <summary>Gets or sets the message to deliver.</summary>
    [Id(1)]
    public FogWaitmsgModel Message { get; set; } = new();
}

/// <summary>One orphan reparent that must be retried.</summary>
[GenerateSerializer]
public sealed class PendingReparentModel
{
    /// <summary>Gets or sets the child PID.</summary>
    [Id(0)]
    public long ChildPid { get; set; }
}

/// <summary>The durable process registry of one cluster.</summary>
[GenerateSerializer]
public sealed class ProcessRegistryState
{
    /// <summary>Gets or sets the processes by PID.</summary>
    [Id(0)]
    public Dictionary<long, ProcessRecordModel> Processes { get; set; } = new();

    /// <summary>Gets or sets the deliveries waiting for a retry.</summary>
    [Id(1)]
    public List<PendingDeliveryModel> Pending { get; set; } = [];

    /// <summary>Gets or sets the reparents waiting for a retry.</summary>
    [Id(2)]
    public List<PendingReparentModel> PendingReparents { get; set; } = [];

    /// <summary>Gets or sets the state format version.</summary>
    [Id(3)]
    public int StateVersion { get; set; } = 1;
}
