using System.Globalization;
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

        Assert.Equal(TestSilo.One, await cluster.SiloOf(parent));
        Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
        Assert.Equal("from-a", await cluster.ReadAsync(child, "/n/shared/hello"));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnExecAndWaitCrossSilos()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain childGrain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(child.ToString(CultureInfo.InvariantCulture));
        FogProcessState spawned = await childGrain.GetStateAsync();

        Assert.False(spawned.Pinned);
        Assert.Null(spawned.HostSilo);

        await childGrain.ExecAsync("/bin/true", ["true"]);
        await childGrain.ExitAsync(string.Empty);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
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

        Assert.Equal(TestSilo.One, await cluster.SiloOf(parent));
        Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
        await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadAsync(child, "/n/shared/hello"));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task OpeningOrCheckingAnUnspawnedProcessIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long pid = await cluster.ReservePidAsync();
        IFogProcessGrain grain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

        InvalidOperationException open = await Assert.ThrowsAsync<InvalidOperationException>(
            () => grain.OpenAtAsync("/tmp/x", 1, 0));
        InvalidOperationException exists = await Assert.ThrowsAsync<InvalidOperationException>(
            () => grain.ExistsAsync("/tmp/x"));

        Assert.Equal("the process has not been spawned", open.Message);
        Assert.Equal("the process has not been spawned", exists.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ExitWithoutAParentIsSafe()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        IFogProcessGrain parentGrain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(parent.ToString(CultureInfo.InvariantCulture));
        await parentGrain.ExecAsync("/bin/true", ["true"]);
        await parentGrain.ExitAsync(string.Empty);

        FogProcessState state = await parentGrain.GetStateAsync();
        Assert.Equal(ProcessPhase.Exited, state.Phase);
        Assert.Equal(string.Empty, state.TerminalStatus);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AKillReturnsTheExactPlan9WaitMessage()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);

        Waitmsg message = await cluster.KillAsync(child);
        Waitmsg waited = await cluster.WaitAsync(parent);

        Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
        Assert.Equal($"child {child}: kill", message.Message);
        Assert.Equal(message.Message, waited.Message);
        await cluster.StopAsync();
    }
}
