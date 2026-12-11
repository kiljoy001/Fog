using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-030 to PG-035: a Dis program runs through the process grain's real exec path.</summary>
public sealed class DisProcessGrainTests
{
    [Fact]
    public async Task ADisHelloWorldRunsAsAGrainAndItsParentSeesItsStdoutAndStatus()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));

        await cluster.ExecAsync(child, "/bin/echo", ["echo", "hello"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal("hello\n", await cluster.StdoutAsync(child));
        Assert.Equal(string.Empty, message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ADisProgramsFailStatusReachesTheParent()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/status", Fixture("status.dis"));

        await cluster.ExecAsync(child, "/bin/status", ["status", "fail"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal($"status {child}: fail:usage", message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AParkedDisProgKeepsItsLocalKernelAndFinishes()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/syspark", Fixture("syspark.dis"));

        await cluster.ExecAsync(child, "/bin/syspark", ["syspark"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal("written\nread x\n", await cluster.StdoutAsync(child));
        Assert.Equal(string.Empty, message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AParkedDisProgDoesNotBlockTheGrainAndKillEndsIt()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/cat", Fixture("cat.dis"));
        await cluster.ExecAsync(child, "/bin/cat", ["cat"]);
        await Task.Delay(200);

        FogProcessState running = await cluster.GrainFactory
            .GetGrain<IFogProcessGrain>(child.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetStateAsync();
        Waitmsg message = await cluster.KillAsync(child);

        Assert.Equal(ProcessPhase.Running, running.Phase);
        Assert.Equal($"cat {child}: kill", message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ARefusedDisImageLeavesTheProcessUnchanged()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/bad", [1, 2, 3]);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(() => cluster.ExecAsync(child, "/bin/bad", ["bad"]));
        FogProcessState state = await cluster.GrainFactory
            .GetGrain<IFogProcessGrain>(child.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetStateAsync();

        Assert.Equal("exec header invalid", error.Message);
        Assert.Equal(ProcessPhase.Spawned, state.Phase);
        Assert.Equal("child", state.Text);
        await cluster.StopAsync();
    }

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
