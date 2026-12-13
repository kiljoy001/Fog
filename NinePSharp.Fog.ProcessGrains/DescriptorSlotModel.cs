using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>One descriptor slot as it crosses a grain boundary.</summary>
[GenerateSerializer]
public sealed class DescriptorSlotModel
{
    /// <summary>Gets or sets the descriptor number.</summary>
    [Id(0)]
    public int Number { get; set; }

    /// <summary>Gets or sets the provider handle identity.</summary>
    [Id(1)]
    public string Handle { get; set; } = string.Empty;

    /// <summary>Gets or sets the namespace path that names an open file, or null for a pipe.</summary>
    [Id(4)]
    public string? Path { get; set; }

    /// <summary>Gets or sets the open mode.</summary>
    [Id(5)]
    public int Mode { get; set; }

    /// <summary>Gets or sets a value indicating whether exec closes the slot.</summary>
    [Id(2)]
    public bool CloseOnExec { get; set; }

    /// <summary>Gets or sets the shared implicit offset.</summary>
    [Id(3)]
    public long Offset { get; set; }
}
