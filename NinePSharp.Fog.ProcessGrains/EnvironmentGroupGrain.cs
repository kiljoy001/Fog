using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="EnvironmentGroupState"/>.</summary>
public sealed class EnvironmentGroupGrain : Grain, IEnvironmentGroupGrain
{
    /// <inheritdoc/>
    public Task<Dictionary<string, string>> SnapshotAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task SetAsync(string name, string value)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<string?> GetAsync(string name)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task UnsetAsync(string name)
        => throw new NotImplementedException();
}
