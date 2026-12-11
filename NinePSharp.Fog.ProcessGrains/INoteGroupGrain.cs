using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable note group shared by processes that did not pass RFNOTEG.</summary>
public interface INoteGroupGrain : IGrainWithStringKey
{
    /// <summary>Gets a snapshot of the member PIDs.</summary>
    Task<long[]> MembersAsync();

    /// <summary>Adds one member.</summary>
    Task AddAsync(long pid);

    /// <summary>Removes one member.</summary>
    Task RemoveAsync(long pid);

    /// <summary>Posts a note to every member but the sender and returns the recipients.</summary>
    Task<long[]> PostAsync(long senderPid, string note);
}
