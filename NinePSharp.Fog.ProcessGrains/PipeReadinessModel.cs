using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>How much a pipe holds and whether its other end has gone.</summary>
[GenerateSerializer]
public sealed class PipeReadinessModel
{
    /// <summary>Gets or sets the queued byte count.</summary>
    [Id(0)]
    public long Queued { get; set; }

    /// <summary>Gets or sets a value indicating whether the other end has hung up.</summary>
    [Id(1)]
    public bool HungUp { get; set; }
}
