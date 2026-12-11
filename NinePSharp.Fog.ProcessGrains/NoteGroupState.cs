namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The members of one note group.</summary>
public sealed class NoteGroupState
{
    /// <summary>Gets a snapshot of the member PIDs.</summary>
    public IReadOnlyList<long> Members
        => throw new NotImplementedException();

    /// <summary>Adds one member.</summary>
    public void Add(long pid)
        => throw new NotImplementedException();

    /// <summary>Removes one member.</summary>
    public void Remove(long pid)
        => throw new NotImplementedException();

    /// <summary>Posts a note to every member but the sender and returns the recipients.</summary>
    public IReadOnlyList<long> Post(long senderPid, string note)
        => throw new NotImplementedException();
}
