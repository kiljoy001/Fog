using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable state of one Fog process grain.</summary>
[GenerateSerializer]
public sealed class FogProcessState
{
    /// <summary>Gets or sets the PID.</summary>
    [Id(0)]
    public long Pid { get; set; }

    /// <summary>Gets or sets the parent's PID, or zero for init.</summary>
    [Id(1)]
    public long ParentPid { get; set; }

    /// <summary>Gets or sets the lifecycle phase.</summary>
    [Id(2)]
    public ProcessPhase Phase { get; set; }

    /// <summary>Gets or sets the terminal status, which is written once.</summary>
    [Id(3)]
    public string? TerminalStatus { get; set; }

    /// <summary>Gets or sets a value indicating whether exec pinned the activation until exit.</summary>
    [Id(4)]
    public bool Pinned { get; set; }

    /// <summary>Gets or sets the silo the activation was pinned to.</summary>
    [Id(5)]
    public string? HostSilo { get; set; }

    /// <summary>Gets or sets the namespace group identity.</summary>
    [Id(6)]
    public string NamespaceGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the descriptor group identity.</summary>
    [Id(7)]
    public string DescriptorGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the environment group identity.</summary>
    [Id(8)]
    public string EnvironmentGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the note group identity.</summary>
    [Id(9)]
    public long NoteGroupId { get; set; }

    /// <summary>Gets or sets the user the process runs as.</summary>
    [Id(10)]
    public string User { get; set; } = string.Empty;

    /// <summary>Gets or sets the program text.</summary>
    [Id(11)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the exec generation, which changes at every committed exec.</summary>
    [Id(12)]
    public long ExecEpoch { get; set; }

    /// <summary>Gets or sets the number of children not yet waited for.</summary>
    [Id(13)]
    public long ChildCount { get; set; }

    /// <summary>Gets or sets the pre-exec descriptor count, kept for an atomic exec refusal.</summary>
    [Id(14)]
    public int DescriptorCount { get; set; }

    /// <summary>Gets or sets the state format version.</summary>
    [Id(15)]
    public int StateVersion { get; set; } = 4;

    /// <summary>Gets or sets the exec arguments.</summary>
    [Id(16)]
    public List<string> Argv { get; set; } = [];

    /// <summary>Gets or sets the notes waiting for a handler.</summary>
    [Id(17)]
    public List<string> Notes { get; set; } = [];

    /// <summary>Gets or sets the child PIDs whose wait was already delivered.</summary>
    [Id(21)]
    public List<long> DeliveredWaitPids { get; set; } = [];

    /// <summary>Gets or sets the namespace root provider.</summary>
    [Id(18)]
    public string RootProvider { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace root device.</summary>
    [Id(19)]
    public string RootDevice { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace root path.</summary>
    [Id(20)]
    public ulong RootPath { get; set; }

    /// <summary>Gets or sets a value indicating whether this is a secret, no-persist process.</summary>
    [Id(22)]
    public bool Secret { get; set; }

    /// <summary>Gets or sets the machine-bound resource key this process requires, or null.</summary>
    [Id(23)]
    public string? Affinity { get; set; }

    /// <summary>Gets or sets the affinity ownership epoch recorded at spawn.</summary>
    [Id(24)]
    public long AffinityEpoch { get; set; }

    /// <summary>Gets or sets the children's terminal messages not yet waited for.</summary>
    [Id(25)]
    public List<FogWaitmsgModel> Waits { get; set; } = [];
}
