using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable, cluster-wide table of machine-bound resource owners.</summary>
public sealed class AffinityRegistryGrain : Grain, IAffinityRegistryGrain
{
    private readonly IPersistentState<AffinityRegistryState> state;

    /// <summary>Creates the registry over its durable state.</summary>
    public AffinityRegistryGrain([PersistentState("affinity-registry")] IPersistentState<AffinityRegistryState> state)
    {
        this.state = state;
    }

    /// <inheritdoc/>
    public async Task<AffinityRecordModel> RegisterAsync(string key, string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        var record = new AffinityRecordModel
        {
            Key = key,
            Silo = silo,
            Epoch = ++state.State.NextEpoch,
            Alive = true,
        };
        state.State.Owners[key] = record;
        await state.WriteStateAsync();
        return record;
    }

    /// <inheritdoc/>
    public Task<AffinityRecordModel?> LookupAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return Task.FromResult(state.State.Owners.GetValueOrDefault(key));
    }

    /// <inheritdoc/>
    public Task<string?> OwnerAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        AffinityRecordModel? record = state.State.Owners.GetValueOrDefault(key);
        return Task.FromResult(record is { Alive: true } ? record.Silo : null);
    }

    /// <inheritdoc/>
    public async Task ClearAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (state.State.Owners.Remove(key))
        {
            await state.WriteStateAsync();
        }
    }

    /// <inheritdoc/>
    public async Task<string[]> FailSiloAsync(string silo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(silo);
        var keys = new List<string>();
        bool changed = false;
        foreach (AffinityRecordModel record in state.State.Owners.Values)
        {
            if (string.Equals(record.Silo, silo, StringComparison.Ordinal))
            {
                keys.Add(record.Key);
                if (record.Alive)
                {
                    record.Alive = false;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            await state.WriteStateAsync();
        }

        return keys.ToArray();
    }
}
