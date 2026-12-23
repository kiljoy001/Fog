using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The cluster-wide registry of processes and the silo epoch each activation ran in.</summary>
public interface IProcessRegistryGrain : IGrainWithStringKey
{
    /// <summary>Records or replaces one process at a spawn or exec boundary.</summary>
    Task RegisterAsync(ProcessRecordModel record);

    /// <summary>Records a process's terminal phase.</summary>
    Task CompleteAsync(long pid, ProcessPhase phase, string? status);

    /// <summary>Reads one registry record, or null.</summary>
    Task<ProcessRecordModel?> GetAsync(long pid);

    /// <summary>Gets the pending deliveries, for diagnostics and tests.</summary>
    Task<PendingDeliveryModel[]> PendingAsync();

    /// <summary>Fails every running process recorded on a dead silo, exactly once.</summary>
    Task FailSiloAsync(string silo);

    /// <summary>Fails every process that depends on a dead machine-bound resource.</summary>
    Task FailAffinityAsync(string[] keys);
}
