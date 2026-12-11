using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-026: a note group posts to every member but the sender.</summary>
public sealed class NoteGroupStateTests
{
    [Fact]
    public void AddRejectsANonPositivePid()
    {
        var group = new NoteGroupState();

        Assert.Throws<ArgumentOutOfRangeException>(() => group.Add(0));
    }

    [Fact]
    public void PostRejectsABlankNote()
    {
        var group = new NoteGroupState();
        group.Add(1);

        Assert.ThrowsAny<ArgumentException>(() => group.Post(0, " "));
    }

    [Fact]
    public void PostExcludesTheSender()
    {
        var group = new NoteGroupState();
        group.Add(1);
        group.Add(2);
        group.Add(3);

        IReadOnlyList<long> recipients = group.Post(1, "alarm");

        Assert.Equal(new long[] { 2, 3 }, recipients);
    }

    [Fact]
    public void RemoveLeavesTheGroup()
    {
        var group = new NoteGroupState();
        group.Add(1);
        group.Add(2);

        group.Remove(1);

        Assert.Equal(new long[] { 2 }, group.Members);
    }

    [Fact]
    public void MembersIsASnapshot()
    {
        var group = new NoteGroupState();
        group.Add(1);
        group.Add(2);

        IReadOnlyList<long> members = group.Members;
        group.Add(3);

        Assert.Equal(new long[] { 1, 2 }, members);
    }
}
