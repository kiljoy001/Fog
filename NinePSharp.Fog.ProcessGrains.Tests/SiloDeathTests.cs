using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-050 to PG-055: a real silo loss, on the three-silo cluster.</summary>
public sealed class SiloDeathTests
{
    [Fact]
    public async Task AParentWaitSeesAnErrorWhenTheChildsSiloDies()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
            await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
            await Task.Delay(200);

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(string.IsNullOrEmpty(message.Message), "the parent saw no error after the silo died");
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AProcessOnADeadSiloIsNotRestarted()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]);
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(20)));

            await cluster.KillSiloAsync(TestSilo.Two);
            await WaitForStoredFailureAsync(cluster, child);
            IFogProcessGrain grain = Grain(cluster, child);
            FogProcessState first = await grain.GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));
            FogProcessState second = await grain.GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(ProcessPhase.Failed, first.Phase);
            Assert.False(string.IsNullOrEmpty(first.TerminalStatus));
            Assert.Equal(first.Phase, second.Phase);
            Assert.Equal(first.TerminalStatus, second.TerminalStatus);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWriteInFlightWhenTheSiloDiesFailsWithoutDuplicating()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]);
            await Task.Delay(50);

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(string.IsNullOrEmpty(message.Message));
            string? content = await TryReadWorkspaceAsync(cluster, "once");
            Assert.True(content is null || content.Length <= 1, $"the write was duplicated: {content?.Length}");
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AChildSurvivesItsParentsSiloAndTheParentIsNotResurrected()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
            await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
            await Task.Delay(200);

            await cluster.KillSiloAsync(TestSilo.One);
            await WaitForAdoptedAsync(cluster.Supervisor, child);
            IFogProcessGrain childGrain = Grain(cluster, child);
            FogProcessState childState = await childGrain.GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(ProcessPhase.Running, childState.Phase);

            FogWaitmsgModel exit = await childGrain.KillAsync("kill").WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal($"spin {child}: kill", exit.Message);
            FogWaitmsgModel observed = await cluster.Supervisor.WaitAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(exit.Message, observed.Message);

            FogProcessState parentState = await Grain(cluster, parent).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(ProcessPhase.Failed, parentState.Phase);
            Assert.False(string.IsNullOrEmpty(parentState.TerminalStatus));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ATerminalStatusIsDeliveredOnceAndSurvivesReactivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));
            await cluster.ExecAsync(child, "/bin/echo", ["echo"]);
            Waitmsg first = await cluster.WaitAsync(parent);
            Assert.Equal(string.Empty, first.Message);

            await Grain(cluster, parent).DeliverWaitAsync(new FogWaitmsgModel { Pid = child, Message = first.Message });
            await AssertNoChildAsync(Grain(cluster, parent));

            await cluster.DeactivateAsync(parent);
            await AssertNoChildAsync(Grain(cluster, parent));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ATerminalStatusIsAnsweredOnceAfterTheParentsSiloDies()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));
            await cluster.ExecAsync(child, "/bin/echo", ["echo"]);
            Waitmsg first = await cluster.WaitAsync(parent);
            Assert.Equal(string.Empty, first.Message);
            await Grain(cluster, parent).ExitAsync(string.Empty);

            await cluster.KillSiloAsync(TestSilo.One);
            FogProcessState state = await Grain(cluster, parent).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(ProcessPhase.Exited, state.Phase);

            await AssertNoChildAsync(Grain(cluster, parent));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWaitAndKillOnADeadGrainReturnTheSameFailure()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
            await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
            await Task.Delay(200);

            await cluster.KillSiloAsync(TestSilo.Two);
            await WaitForStoredFailureAsync(cluster, child);
            IFogProcessGrain grain = Grain(cluster, child);
            FogWaitmsgModel kill = await grain.KillAsync("kill").WaitAsync(TimeSpan.FromSeconds(10));
            FogWaitmsgModel wait = await grain.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(string.IsNullOrEmpty(kill.Message));
            Assert.Equal(kill.Message, wait.Message);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AFailedNotificationIsRetriedUntilTheParentSeesTheError()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithFailureFaultAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
            await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
            await Task.Delay(200);

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(string.IsNullOrEmpty(message.Message), "the parent did not get the error after the retried notification");
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AFailedRegistryCallIsRetriedUntilTheSiloIsFailed()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithRegistryFaultAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
            await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
            await Task.Delay(200);

            FaultOnceSiloFailureSink.Arm(TimeSpan.FromSeconds(3));
            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(string.IsNullOrEmpty(message.Message), "the parent did not get the error after the registry retry");
        }
        finally
        {
            FaultOnceSiloFailureSink.Reset();
            await cluster.StopAsync();
        }
    }

    private static async Task AssertNoChildAsync(IFogProcessGrain parent)
    {
        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => parent.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal("no child", error.Message);
    }

    // Reads the stored state, so that the wait does not itself start the dead process's grain again.
    private static async Task WaitForStoredFailureAsync(FogProcessCluster cluster, long pid)
    {
        for (int attempt = 0; attempt < 300; attempt++)
        {
            if (cluster.Stored(pid)?.Phase == ProcessPhase.Failed)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"process {pid} was not stored as failed after its silo died");
    }

    private static async Task WaitForAdoptedAsync(ISupervisorGrain supervisor, long child)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if ((await supervisor.AdoptedAsync()).Contains(child))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"the supervisor did not adopt {child}");
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static async Task<string?> TryReadWorkspaceAsync(FogProcessCluster cluster, string name)
    {
        try
        {
            return await cluster.ReadWorkspaceAsync(name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
