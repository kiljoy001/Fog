using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The result of starting a Dis image on a process grain.</summary>
[GenerateSerializer]
public sealed class FogStartResultModel
{
    /// <summary>Gets or sets a value indicating whether the image started.</summary>
    [Id(0)]
    public bool Started { get; set; }

    /// <summary>Gets or sets the refusal text when the image did not start.</summary>
    [Id(1)]
    public string Error { get; set; } = string.Empty;
}
