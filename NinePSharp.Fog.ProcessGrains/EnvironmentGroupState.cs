namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The shared environment variables of one environment group.</summary>
public sealed class EnvironmentGroupState
{
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

    /// <summary>Gets a stable snapshot of the variables.</summary>
    public IReadOnlyDictionary<string, string> Snapshot()
        => new Dictionary<string, string>(values, StringComparer.Ordinal);

    /// <summary>Sets one variable.</summary>
    public void Set(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        values[name] = value;
    }

    /// <summary>Gets one variable, or null.</summary>
    public string? Get(string name) => values.GetValueOrDefault(name);

    /// <summary>Removes one variable.</summary>
    public void Unset(string name) => values.Remove(name);

    /// <summary>Copies the group, as RFENVG copies it.</summary>
    public EnvironmentGroupState Copy()
    {
        var copy = new EnvironmentGroupState();
        foreach ((string name, string value) in values)
        {
            copy.Set(name, value);
        }

        return copy;
    }
}
