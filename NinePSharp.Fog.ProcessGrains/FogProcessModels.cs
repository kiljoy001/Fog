#pragma warning disable SA1649 // The spawn model is filed with the other grain models until the family is split.

using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>A spawn request as it crosses a grain boundary.</summary>
[GenerateSerializer]
public sealed class FogProcessSpawnModel
{
    /// <summary>Gets or sets the parent's PID.</summary>
    [Id(0)]
    public long ParentPid { get; set; }

    /// <summary>Gets or sets the rfork flags.</summary>
    [Id(1)]
    public int Flags { get; set; }

    /// <summary>Gets or sets the user.</summary>
    [Id(2)]
    public string User { get; set; } = string.Empty;

    /// <summary>Gets or sets the text.</summary>
    [Id(3)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace group identity.</summary>
    [Id(4)]
    public string NamespaceGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the descriptor group identity.</summary>
    [Id(5)]
    public string DescriptorGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the environment group identity.</summary>
    [Id(6)]
    public string EnvironmentGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the note group identity.</summary>
    [Id(7)]
    public long NoteGroupId { get; set; }

    /// <summary>Gets or sets the machine-bound resource key, or null.</summary>
    [Id(8)]
    public string? Affinity { get; set; }

    /// <summary>Gets or sets the namespace root provider.</summary>
    [Id(9)]
    public string RootProvider { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace root device.</summary>
    [Id(10)]
    public string RootDevice { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace root path.</summary>
    [Id(11)]
    public ulong RootPath { get; set; }

    /// <summary>Gets or sets a value indicating whether this is a secret, no-persist process.</summary>
    [Id(12)]
    public bool Secret { get; set; }
}
