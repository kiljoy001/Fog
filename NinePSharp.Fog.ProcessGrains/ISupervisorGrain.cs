using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable supervisor that adopts orphans and observes their exits.</summary>
public interface ISupervisorGrain : IGrainWithStringKey
{
    /// <summary>Records one adopted child.</summary>
    Task AdoptAsync(long pid);

    /// <summary>Delivers one child's terminal message to the supervisor.</summary>
    Task DeliverWaitAsync(FogWaitmsgModel message);

    /// <summary>Waits for the next terminal message, however long that takes.</summary>
    [ResponseTimeout(ProcessWait.Limit)]
    Task<FogWaitmsgModel> WaitAsync(CancellationToken cancellationToken);

    /// <summary>Gets the adopted PIDs.</summary>
    Task<long[]> AdoptedAsync();
}
