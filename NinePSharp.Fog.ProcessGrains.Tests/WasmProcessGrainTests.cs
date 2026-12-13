using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-040 to PG-044: WASM programs run through the process grain's own exec path.</summary>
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
            WasmHelper.KillAll();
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
            WasmHelper.KillAll();
            await cluster.StopAsync();
        }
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
