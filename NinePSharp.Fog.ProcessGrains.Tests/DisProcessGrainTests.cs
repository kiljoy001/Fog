using System.Text;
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
        Assert.False(await cluster.FileExistsAsync(child, $"/tmp/echo-{child}"), "a loaded image is left in /tmp");

        FogProcessState state = await Grain(cluster, child).GetStateAsync();
        DescriptorSlotModel[] slots = await cluster.GrainFactory
            .GetGrain<IDescriptorGroupGrain>(state.DescriptorGroupId)
            .SnapshotAsync();
        Assert.DoesNotContain(slots, slot => slot.Path?.Contains($"/tmp/echo-{child}", StringComparison.Ordinal) == true);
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

        // Inferno's convention: DisVm.Status strips the raised "fail:" prefix, so the status is "usage".
        Assert.Equal($"status {child}: usage", message.Message);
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
        IFogProcessGrain grain = Grain(cluster, child);

        FogProcessState running = await grain.GetStateAsync();
        bool completeBeforeKill = await grain.IsRunCompleteAsync();
        Waitmsg message = await cluster.KillAsync(child);

        Assert.Equal(ProcessPhase.Running, running.Phase);
        Assert.False(completeBeforeKill);
        Assert.Equal($"cat {child}: kill", message.Message);
        Assert.True(await grain.IsRunCompleteAsync());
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

    [Fact]
    public async Task StdoutBeforeStartIsEmpty()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);

        Assert.Equal(string.Empty, await cluster.StdoutAsync(child));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task StartOnAnUnspawnedGrainIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long pid = await cluster.ReservePidAsync();

        FogStartResultModel result = await Grain(cluster, pid).StartAsync("/bin/echo", Fixture("echo.dis"), ["echo"]);

        Assert.False(result.Started);
        Assert.Equal("the process has not been spawned", result.Error);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task StartRejectsMissingArguments()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = Grain(cluster, child);
        byte[] image = Fixture("echo.dis");

        FogStartResultModel blank = await grain.StartAsync(string.Empty, image, ["echo"]);
        FogStartResultModel noImage = await grain.StartAsync("/bin/echo", null!, ["echo"]);
        FogStartResultModel noArgs = await grain.StartAsync("/bin/echo", image, null!);

        Assert.Equal("bad argument", blank.Error);
        Assert.Equal("bad argument", noImage.Error);
        Assert.Equal("bad argument", noArgs.Error);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task StartTwiceIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));
        await cluster.ExecAsync(child, "/bin/echo", ["echo", "hello"]);

        FogStartResultModel result = await Grain(cluster, child).StartAsync("/bin/echo", Fixture("echo.dis"), ["echo", "hello"]);

        Assert.False(result.Started);
        Assert.Equal("the process has already started", result.Error);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task StartAfterExitIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = Grain(cluster, child);
        await grain.ExecAsync("/bin/true", ["true"]);
        await grain.ExitAsync(string.Empty);

        FogStartResultModel result = await grain.StartAsync("/bin/echo", Fixture("echo.dis"), ["echo"]);

        Assert.False(result.Started);
        Assert.Equal("the process has ended", result.Error);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task KillOnATerminalProcessReturnsItsMessage()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = Grain(cluster, child);
        await grain.ExecAsync("/bin/true", ["true"]);
        await grain.ExitAsync(string.Empty);

        FogWaitmsgModel message = await grain.KillAsync("kill");

        Assert.Equal(string.Empty, message.Message);
        Assert.Equal(child, message.Pid);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task StateAfterRunSurvivesDeactivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));
        await cluster.ExecAsync(child, "/bin/echo", ["echo", "hello"]);
        await cluster.WaitAsync(parent);

        await cluster.DeactivateAsync(child);
        FogProcessState state = await Grain(cluster, child).GetStateAsync();

        Assert.Equal(ProcessPhase.Exited, state.Phase);
        Assert.Equal("echo", state.Text);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task DeactivatingARunningDisProcessCancelsTheRun()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/cat", Fixture("cat.dis"));
        await cluster.ExecAsync(child, "/bin/cat", ["cat"]);
        await Task.Delay(200);
        IFogProcessGrain grain = Grain(cluster, child);

        await cluster.DeactivateAsync(child);

        FogProcessState state = await grain.GetStateAsync();
        Assert.Equal(ProcessPhase.Failed, state.Phase);
        Assert.Equal("sys: deactivated", state.TerminalStatus);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ANonKillNoteDoesNotCancelTheRun()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/cat", Fixture("cat.dis"));
        await cluster.ExecAsync(child, "/bin/cat", ["cat"]);
        await Task.Delay(200);
        IFogProcessGrain grain = Grain(cluster, child);

        FogWaitmsgModel message = await grain.KillAsync("alarm");

        Assert.Equal(string.Empty, message.Message);
        Assert.False(await grain.IsRunCompleteAsync());
        Assert.Contains("alarm", (await grain.GetStateAsync()).Notes);
        await cluster.KillAsync(child);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AChildWhoseGroupHoldsFileDescriptorsStillGetsItsStdio()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        await cluster.BindAsync(parent, "/n/shared", "/n/shared");
        Assert.True(await cluster.OpenAtAsync(parent, "/n/shared/hello", 2, 0));
        Assert.True(await cluster.OpenAtAsync(parent, "/n/shared/hello", 2, 1));
        long child = await cluster.SpawnAsync(parent, RforkFlags.Proc, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/echo", Fixture("echo.dis"));

        await cluster.ExecAsync(child, "/bin/echo", ["echo", "hello"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal("hello\n", await cluster.StdoutAsync(child));
        Assert.Equal(string.Empty, message.Message);

        FogProcessState state = await Grain(cluster, child).GetStateAsync();
        DescriptorSlotModel[] slots = await cluster.GrainFactory
            .GetGrain<IDescriptorGroupGrain>(state.DescriptorGroupId)
            .SnapshotAsync();
        Assert.DoesNotContain(slots, slot => slot.Path?.Contains("/n/shared/hello", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(slots, slot => slot.Path?.Contains($"/tmp/echo-{child}", StringComparison.Ordinal) == true);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ADisChildOnAnotherSiloReadsTheParentsNamespaceAtTheParentsOffset()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Proc, TestSilo.Two);
        await cluster.BindAsync(parent, "/n/shared", "/n/shared");
        Assert.True(await cluster.OpenAtAsync(parent, "/n/shared/hello", 2, 3));

        FogProcessState parentState = await Grain(cluster, parent).GetStateAsync();
        DescriptorSlotModel[] shared = await cluster.GrainFactory
            .GetGrain<IDescriptorGroupGrain>(parentState.DescriptorGroupId)
            .SnapshotAsync();
        DescriptorSlotModel file = Assert.Single(shared, slot => slot.Path is not null);
        Assert.Equal(3, file.Number);

        await cluster.InstallAsync(child, "/bin/readfd3", Fixture("readfd3.dis"));

        await cluster.ExecAsync(child, "/bin/readfd3", ["readfd3"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
        Assert.Equal("om-a", await cluster.StdoutAsync(child));
        Assert.Equal(string.Empty, message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ADisKillEndsASpinningProgram()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
        await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
        await Task.Delay(200);
        IFogProcessGrain grain = Grain(cluster, child);

        Waitmsg message = await cluster.KillAsync(child);

        Assert.Equal($"spin {child}: kill", message.Message);
        Assert.True(await grain.IsRunCompleteAsync());
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ADisKillRemovesAnOrCloseDescriptor()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        string path = "/tmp/s" + Guid.NewGuid().ToString("N")[..6];
        byte[] image = Fixture("orclose.dis");
        int at = image.AsSpan().IndexOf(Encoding.UTF8.GetBytes("/tmp/scratch"));
        Assert.True(at >= 0, "the orclose image has no scratch path to substitute");
        Encoding.UTF8.GetBytes(path).CopyTo(image, at);
        await cluster.InstallAsync(child, "/bin/orclose", image);
        await cluster.ExecAsync(child, "/bin/orclose", ["orclose"]);
        await WaitForFileAsync(cluster, child, path, exists: true, TimeSpan.FromSeconds(10));

        Waitmsg message = await cluster.KillAsync(child);
        await WaitForFileAsync(cluster, child, path, exists: false, TimeSpan.FromSeconds(10));

        Assert.Equal($"orclose {child}: kill", message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ADisUncaughtExceptionStatusReachesTheParent()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/status", Fixture("status.dis"));

        await cluster.ExecAsync(child, "/bin/status", ["status", "bounds"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal($"status {child}: array bounds error", message.Message);
        await cluster.StopAsync();
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static async Task WaitForFileAsync(FogProcessCluster cluster, long pid, string path, bool exists, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await cluster.FileExistsAsync(pid, path) == exists)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"{path} was {(exists ? "not created" : "not removed")} within {timeout}");
    }

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
