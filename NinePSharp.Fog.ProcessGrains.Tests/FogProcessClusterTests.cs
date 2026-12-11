using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-020 to PG-029: three silos, forced placement, spawn, exec, wait, kill and a shared mount.</summary>
public sealed class FogProcessClusterTests
{
    [Fact]
    public async Task AForkOnAnotherSiloSharesTheParentsMount()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        await cluster.BindAsync(parent, "/n/shared", "/n/shared");
        long child = await cluster.SpawnAsync(parent, RforkFlags.Proc, TestSilo.Two);

        Assert.Equal(TestSilo.One, cluster.SiloOf(parent));
        Assert.Equal(TestSilo.Two, cluster.SiloOf(child));
        Assert.Equal("from-a", await cluster.ReadAsync(child, "/n/shared/hello"));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnExecAndWaitCrossSilos()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);

        await cluster.ExecAsync(child, "/bin/true", ["true"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal(TestSilo.Two, cluster.SiloOf(child));
        Assert.Equal(child, message.Pid);
        Assert.Equal(string.Empty, message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AnRFNAMEGForkOnAnotherSiloDoesNotSeeTheParentsMount()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Nameg, TestSilo.Two);
        await cluster.BindAsync(parent, "/n/shared", "/n/shared");

        Assert.Equal(TestSilo.One, cluster.SiloOf(parent));
        Assert.Equal(TestSilo.Two, cluster.SiloOf(child));
        await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadAsync(child, "/n/shared/hello"));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AKillReturnsTheExactPlan9WaitMessage()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);

        Waitmsg message = await cluster.KillAsync(child);

        Assert.Equal(TestSilo.Two, cluster.SiloOf(child));
        Assert.Equal($"child {child}: kill", message.Message);
        await cluster.StopAsync();
    }
}
