#pragma warning disable SA1402 // The affinity record and its durable table are one unit.
#pragma warning disable SA1649 // The file is named for the registry state.
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>One machine-bound resource and the silo and epoch that own it.</summary>
[GenerateSerializer]
public sealed class AffinityRecordModel
{
    /// <summary>Gets or sets the resource key.</summary>
    [Id(0)]
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the owner silo address.</summary>
    [Id(1)]
    public string Silo { get; set; } = string.Empty;

    /// <summary>Gets or sets the ownership epoch, which changes at every registration.</summary>
    [Id(2)]
    public long Epoch { get; set; }

    /// <summary>Gets or sets a value indicating whether the recorded owner is still alive.</summary>
    [Id(3)]
    public bool Alive { get; set; } = true;
}

/// <summary>The durable machine-bound resource ownership table.</summary>
[GenerateSerializer]
public sealed class AffinityRegistryState
{
    /// <summary>Gets or sets the records by resource key.</summary>
    [Id(0)]
    public Dictionary<string, AffinityRecordModel> Owners { get; set; } = new();

    /// <summary>Gets or sets the last epoch handed out.</summary>
    [Id(1)]
    public long NextEpoch { get; set; }

    /// <summary>Gets or sets the state format version.</summary>
    [Id(2)]
    public int StateVersion { get; set; } = 1;
}
