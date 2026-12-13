using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-013: a fresh durable state has the documented empty defaults.</summary>
public sealed class FogProcessStateTests
{
    [Fact]
    public void NewStateHasEmptyStringsAndLists()
    {
        var state = new FogProcessState();

        Assert.Equal(string.Empty, state.NamespaceGroupId);
        Assert.Equal(string.Empty, state.DescriptorGroupId);
        Assert.Equal(string.Empty, state.EnvironmentGroupId);
        Assert.Equal(string.Empty, state.User);
        Assert.Equal(string.Empty, state.Text);
        Assert.Equal(string.Empty, state.RootProvider);
        Assert.Equal(string.Empty, state.RootDevice);
        Assert.Empty(state.Argv);
        Assert.Empty(state.Notes);
        Assert.Equal(1, state.StateVersion);
    }
}
