using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="EnvironmentGroupState"/>.</summary>
public sealed class EnvironmentGroupGrain : Grain, IEnvironmentGroupGrain
{
    private readonly EnvironmentGroupState group = new();

    /// <inheritdoc/>
    public Task<Dictionary<string, string>> SnapshotAsync()
        => Task.FromResult(new Dictionary<string, string>(group.Snapshot(), StringComparer.Ordinal));

    /// <inheritdoc/>
    public Task SetAsync(string name, string value)
    {
        group.Set(name, value);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string?> GetAsync(string name)
        => Task.FromResult(group.Get(name));

    /// <inheritdoc/>
    public Task UnsetAsync(string name)
    {
        group.Unset(name);
        return Task.CompletedTask;
    }
}
