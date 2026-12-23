using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>A read-only snapshot of one process's identity, placement and lifecycle.</summary>
[GenerateSerializer]
public sealed class FogProcessStatusModel
{
    /// <summary>Gets or sets the PID.</summary>
    [Id(0)]
    public long Pid { get; set; }

    /// <summary>Gets or sets the parent PID, or zero for init.</summary>
    [Id(1)]
    public long ParentPid { get; set; }

    /// <summary>Gets or sets the lifecycle phase.</summary>
    [Id(2)]
    public ProcessPhase Phase { get; set; }

    /// <summary>Gets or sets the terminal status, if any.</summary>
    [Id(3)]
    public string? TerminalStatus { get; set; }

    /// <summary>Gets or sets the silo this activation is running on.</summary>
    [Id(4)]
    public string HostSilo { get; set; } = string.Empty;

    /// <summary>Gets or sets the activation identity.</summary>
    [Id(5)]
    public string ActivationId { get; set; } = string.Empty;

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

    /// <summary>Gets or sets the machine-bound resource key, or null.</summary>
    [Id(10)]
    public string? Affinity { get; set; }
}
