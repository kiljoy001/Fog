using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="NoteGroupState"/>.</summary>
public sealed class NoteGroupGrain : Grain, INoteGroupGrain
{
    private readonly NoteGroupState group = new();

    /// <inheritdoc/>
    public Task<long[]> MembersAsync()
        => Task.FromResult(group.Members.ToArray());

    /// <inheritdoc/>
    public Task AddAsync(long pid)
    {
        group.Add(pid);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task RemoveAsync(long pid)
    {
        group.Remove(pid);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<long[]> PostAsync(long senderPid, string note)
        => Task.FromResult(group.Post(senderPid, note).ToArray());
}
