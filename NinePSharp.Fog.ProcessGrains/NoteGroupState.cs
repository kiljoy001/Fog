namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The members of one note group.</summary>
public sealed class NoteGroupState
{
    private readonly SortedSet<long> members = new();

    /// <summary>Gets a snapshot of the member PIDs.</summary>
    public IReadOnlyList<long> Members => members.ToArray();

    /// <summary>Adds one member.</summary>
    public void Add(long pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        members.Add(pid);
    }

    /// <summary>Removes one member.</summary>
    public void Remove(long pid) => members.Remove(pid);

    /// <summary>Posts a note to every member but the sender and returns the recipients.</summary>
    public IReadOnlyList<long> Post(long senderPid, string note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        return members.Where(pid => pid != senderPid).ToArray();
    }
}
