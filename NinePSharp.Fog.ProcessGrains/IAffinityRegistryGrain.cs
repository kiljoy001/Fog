using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Records which silo owns a machine-bound resource, with a durable epoch.</summary>
public interface IAffinityRegistryGrain : IGrainWithStringKey
{
    /// <summary>Records the owner silo of one resource and returns its new epoch.</summary>
    Task<AffinityRecordModel> RegisterAsync(string key, string silo);

    /// <summary>Reads one resource record, including a dead owner, or null when unknown.</summary>
    Task<AffinityRecordModel?> LookupAsync(string key);

    /// <summary>Gets the owner silo, or null when the resource is unknown or its owner is dead.</summary>
    Task<string?> OwnerAsync(string key);

    /// <summary>Clears one resource, as its owner's death does.</summary>
    Task ClearAsync(string key);

    /// <summary>Marks every resource owned by one dead silo as dead and returns their keys.</summary>
    Task<string[]> FailSiloAsync(string silo);
}
