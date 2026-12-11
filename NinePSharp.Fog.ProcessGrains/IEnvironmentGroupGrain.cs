using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable environment group shared by processes that did not pass RFENVG.</summary>
public interface IEnvironmentGroupGrain : IGrainWithStringKey
{
    /// <summary>Gets a stable snapshot of the variables.</summary>
    Task<Dictionary<string, string>> SnapshotAsync();

    /// <summary>Sets one variable.</summary>
    Task SetAsync(string name, string value);

    /// <summary>Gets one variable, or null.</summary>
    Task<string?> GetAsync(string name);

    /// <summary>Removes one variable.</summary>
    Task UnsetAsync(string name);
}
