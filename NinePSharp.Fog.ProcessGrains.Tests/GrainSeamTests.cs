using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>The grain seams refuse a sink made without a factory or a group.</summary>
public sealed class GrainSeamTests
{
    [Fact]
    public void ADescriptorSinkNeedsAFactory()
    {
        Assert.Throws<ArgumentNullException>(() => new GrainDescriptorSink(null!, "fd-1"));
    }

    [Fact]
    public async Task ADescriptorSinkNeedsAGroupId()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();

        Assert.Throws<ArgumentException>(() => new GrainDescriptorSink(cluster.GrainFactory, string.Empty));
        Assert.Throws<ArgumentException>(() => new GrainDescriptorSink(cluster.GrainFactory, "   "));
        await cluster.StopAsync();
    }
}
