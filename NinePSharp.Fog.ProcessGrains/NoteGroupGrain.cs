using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="NoteGroupState"/>.</summary>
public sealed class NoteGroupGrain : Grain, INoteGroupGrain
{
    /// <inheritdoc/>
    public Task<long[]> MembersAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task AddAsync(long pid)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task RemoveAsync(long pid)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<long[]> PostAsync(long senderPid, string note)
        => throw new NotImplementedException();
}
