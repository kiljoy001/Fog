namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The shared environment variables of one environment group.</summary>
public sealed class EnvironmentGroupState
{
    /// <summary>Gets a stable snapshot of the variables.</summary>
    public IReadOnlyDictionary<string, string> Snapshot()
        => throw new NotImplementedException();

    /// <summary>Sets one variable.</summary>
    public void Set(string name, string value)
        => throw new NotImplementedException();

    /// <summary>Gets one variable, or null.</summary>
    public string? Get(string name)
        => throw new NotImplementedException();

    /// <summary>Removes one variable.</summary>
    public void Unset(string name)
        => throw new NotImplementedException();

    /// <summary>Copies the group, as RFENVG copies it.</summary>
    public EnvironmentGroupState Copy()
        => throw new NotImplementedException();
}
