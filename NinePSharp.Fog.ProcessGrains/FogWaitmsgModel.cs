using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>A wait message as it crosses a grain boundary.</summary>
[GenerateSerializer]
public sealed class FogWaitmsgModel
{
    /// <summary>Gets or sets the child's PID.</summary>
    [Id(0)]
    public long Pid { get; set; }

    /// <summary>Gets or sets the terminal message.</summary>
    [Id(1)]
    public string Message { get; set; } = string.Empty;
}
