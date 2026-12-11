using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-024: the environment group is shared, copied or emptied by rfork.</summary>
public sealed class EnvironmentGroupStateTests
{
    [Fact]
    public void SetThenGetReturnsTheValue()
    {
        var group = new EnvironmentGroupState();

        group.Set("region", "north");

        Assert.Equal("north", group.Get("region"));
        Assert.Equal("north", group.Snapshot()["region"]);
    }

    [Fact]
    public void UnsetRemovesTheVariable()
    {
        var group = new EnvironmentGroupState();
        group.Set("region", "north");

        group.Unset("region");

        Assert.Null(group.Get("region"));
        Assert.DoesNotContain("region", group.Snapshot().Keys);
    }

    [Fact]
    public void CopyIsIsolatedFromTheParent()
    {
        var parent = new EnvironmentGroupState();
        parent.Set("region", "north");

        EnvironmentGroupState child = parent.Copy();
        child.Set("region", "south");

        Assert.Equal("north", parent.Get("region"));
        Assert.Equal("south", child.Get("region"));
    }
}
