using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-040 to PG-044: WASM programs run through the process grain's own exec path.</summary>
[Collection("wasm-helpers")]
public sealed class WasmProcessGrainTests
{
    [Fact]
    public async Task AWasmHelloWorldRunsThroughTheGrain()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/hello", Fixture("hello.wasm"));

        await cluster.ExecAsync(child, "/bin/hello", ["hello"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal("hello", await cluster.StdoutAsync(child));
        Assert.Equal(string.Empty, message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AWasmExitStatusReachesTheParent()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/report", Fixture("exit-3.wasm"));

        await cluster.ExecAsync(child, "/bin/report", ["report"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal($"report {child}: wasm-exit 3", message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AWasmTrapStatusKeepsItsText()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/report", Fixture("trap-after-write.wasm"));

        await cluster.ExecAsync(child, "/bin/report", ["report"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal("partial", await cluster.StdoutAsync(child));
        Assert.Equal($"report {child}: wasm-trap: unreachable", message.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AComponentHeaderIsRefusedThroughTheGrain()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/app", [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00]);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => cluster.ExecAsync(child, "/bin/app", ["app"]));
        FogProcessState state = await cluster.GrainFactory
            .GetGrain<IFogProcessGrain>(child.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetStateAsync();

        Assert.Equal("component header invalid", error.Message);
        Assert.Equal(ProcessPhase.Spawned, state.Phase);
        Assert.Equal("child", state.Text);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AProcessGrainUsesTheStandardDeviceBinds()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/hello", Fixture("hello.wasm"));

        await cluster.ExecAsync(child, "/bin/hello", ["hello"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal(string.Empty, message.Message);
        Assert.Equal("hello", await cluster.StdoutAsync(child));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AWasmHelloWorldRunsThroughTheHelper()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/hello", Fixture("hello.wasm"));

            await cluster.ExecAsync(child, "/bin/hello", ["hello"]);
            Waitmsg message = await cluster.WaitAsync(parent);

            Assert.Equal("hello", await cluster.StdoutAsync(child));
            Assert.Equal(string.Empty, message.Message);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ASpinningWasmHelperIsKilledThroughTheGrain()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        long child = 0;
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, child, "ready");
            IFogProcessGrain grain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(
                child.ToString(System.Globalization.CultureInfo.InvariantCulture));

            FogWaitmsgModel first = await grain.KillAsync("kill").WaitAsync(TimeSpan.FromSeconds(15));
            FogWaitmsgModel second = await grain.KillAsync("kill");

            Assert.Equal($"report {child}: kill", first.Message);
            Assert.Equal(first.Message, second.Message);
            Assert.True(await grain.IsRunCompleteAsync());
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWasmExitStatusReachesTheParentInTheHelper()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/report", Fixture("exit-3.wasm"));

            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            Waitmsg message = await cluster.WaitAsync(parent);

            Assert.Equal($"report {child}: wasm-exit 3", message.Message);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWasmBadPreambleIsRefusedThroughTheGrain()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/app", [0x00, 0x61, 0x73, 0x6d, 0x02, 0x00, 0x00, 0x00]);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => cluster.ExecAsync(child, "/bin/app", ["app"]));
        FogProcessState state = await cluster.GrainFactory
            .GetGrain<IFogProcessGrain>(child.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetStateAsync();

        Assert.Equal("exec header invalid", error.Message);
        Assert.Equal(ProcessPhase.Spawned, state.Phase);
        Assert.Equal("child", state.Text);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AParentOpenedDirectoryIsAPreopenForTheGuest()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        await cluster.BindAsync(parent, "/n/shared", "/n/shared");
        await cluster.SeedAsync("report", "daily");
        IFogProcessGrain parentGrain = Grain(cluster, parent);
        Assert.True(await parentGrain.OpenDirectoryAtAsync("/n/shared", 3));
        long child = await cluster.SpawnAsync(parent, RforkFlags.Proc, TestSilo.Two);
        await cluster.InstallAsync(child, "/bin/preopen", Fixture("helper-read.wasm"));

        await cluster.ExecAsync(child, "/bin/preopen", ["preopen"]);
        Waitmsg message = await cluster.WaitAsync(parent);

        Assert.Equal(string.Empty, message.Message);
        Assert.Equal("daily", await cluster.StdoutAsync(child));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task AWasmAdmissionHoldsTheSecondHelperUntilTheFirstIsKilled()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmAdmissionAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long first = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(first, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.ExecAsync(first, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, first, "ready");

            long second = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(second, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.ExecAsync(second, "/bin/report", ["report"]);
            await Task.Delay(500);
            Assert.DoesNotContain("ready", await cluster.StdoutAsync(second));

            FogWaitmsgModel firstKill = await Grain(cluster, first).KillAsync("kill");
            Assert.Equal($"report {first}: kill", firstKill.Message);

            await WaitForOutputAsync(cluster, second, "ready");
            FogWaitmsgModel secondKill = await Grain(cluster, second).KillAsync("kill");
            Assert.Equal($"report {second}: kill", secondKill.Message);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWasmWallLimitEndsTheHelper()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmWallLimitAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/report", Fixture("spin-ready.wasm"));

            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(15));

            Assert.Equal($"report {child}: timeout", message.Message);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AHelperIsAChildOfTheSiloProcessOnALoopbackChannel()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/report", Fixture("spin-ready.wasm"));
            var before = new HashSet<int>(WasmHelper.RunningIds);

            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, child, "ready");
            int helper = await WaitForNewHelperAsync(before);

            string stat = await File.ReadAllTextAsync($"/proc/{helper}/stat");
            int ppid = int.Parse(stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
            string arguments = (await File.ReadAllTextAsync($"/proc/{helper}/cmdline")).Replace('\0', ' ');
            Assert.Equal(Environment.ProcessId, ppid);
            Assert.Contains("--fd", arguments, StringComparison.Ordinal);
            Assert.Contains("--parent-fd", arguments, StringComparison.Ordinal);
            Assert.DoesNotContain("tcp", arguments, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("http", arguments, StringComparison.OrdinalIgnoreCase);

            FogWaitmsgModel kill = await Grain(cluster, child).KillAsync("kill");
            Assert.Equal($"report {child}: kill", kill.Message);
            await WaitForProcessGoneAsync(helper);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AReapedHelperHasNoProcEntryAndKeepsItsKillStatus()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, child, "ready");
            IFogProcessGrain grain = Grain(cluster, child);
            Assert.True(await grain.HasProcEntryAsync());

            FogWaitmsgModel first = await grain.KillAsync("kill");
            Assert.Equal($"report {child}: kill", first.Message);
            Assert.False(await grain.HasProcEntryAsync());
            await Task.Delay(200);
            Assert.Equal("kill", (await grain.GetStateAsync()).TerminalStatus);
            FogWaitmsgModel second = await grain.KillAsync("kill");
            Assert.Equal(first.Message, second.Message);
            Assert.False(await grain.HasProcEntryAsync());
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static async Task<int> WaitForNewHelperAsync(HashSet<int> before)
    {
        for (int attempt = 0; attempt < 150; attempt++)
        {
            int? found = WasmHelper.RunningIds.Where(id => !before.Contains(id)).Cast<int?>().FirstOrDefault();
            if (found is { } helper)
            {
                return helper;
            }

            await Task.Delay(100);
        }

        Assert.Fail("the helper process was not started");
        return 0;
    }

    private static async Task WaitForProcessGoneAsync(int pid)
    {
        for (int attempt = 0; attempt < 150; attempt++)
        {
            if (!Directory.Exists($"/proc/{pid}"))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"helper {pid} was not reaped");
    }

    private static async Task WaitForOutputAsync(FogProcessCluster cluster, long pid, string text)
    {
        for (int attempt = 0; attempt < 150; attempt++)
        {
            if ((await cluster.StdoutAsync(pid)).Contains(text, StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"the program did not write {text}");
    }

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
