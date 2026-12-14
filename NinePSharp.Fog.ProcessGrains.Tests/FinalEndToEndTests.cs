using System.Globalization;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>The final cross-silo acceptance runs: Dis and WASM on a three-silo cluster with a real silo death.</summary>
[Collection("wasm-helpers")]
public sealed class FinalEndToEndTests
{
    [Fact]
    public async Task ADisProcessRunsAcrossThreeSilosAndDiesWithItsSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]);
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(10)));

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));
            FogProcessState state = await Grain(cluster, child).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(string.IsNullOrEmpty(message.Message));
            Assert.Equal(ProcessPhase.Failed, state.Phase);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AWasmHelperRunsAcrossThreeSilosAndDiesWithItsSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithWasmHelperAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long keeper = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            string siloOne = cluster.SiloAddress(TestSilo.One);
            string siloTwo = cluster.SiloAddress(TestSilo.Two);
            await cluster.InstallAsync(keeper, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.InstallAsync(child, "/bin/report", Fixture("spin-ready.wasm"));
            await cluster.ExecAsync(keeper, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, keeper, "ready");
            int oneHelper = await WaitForNewHelperAsync(siloOne, new HashSet<int>());
            await cluster.ExecAsync(child, "/bin/report", ["report"]);
            await WaitForOutputAsync(cluster, child, "ready");
            int twoHelper = await WaitForNewHelperAsync(siloTwo, new HashSet<int>());

            // In-process KillSiloAsync stops the silo host, not the test-host process that holds
            // the helper's parent pipe, so the real ParentGuard EOF cannot fire here. The silo-stop
            // participant reaps only the dead silo's helpers; a real silo process death still ends
            // its helpers through the ParentGuard EOF.
            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));
            FogProcessState state = await Grain(cluster, child).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(string.IsNullOrEmpty(message.Message));
            Assert.Equal(ProcessPhase.Failed, state.Phase);
            await WaitForProcessGoneAsync(twoHelper);
            Assert.Contains(oneHelper, WasmHelper.RunningIdsOf(siloOne));
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            await cluster.StopAsync();
        }
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    private static async Task<int> WaitForNewHelperAsync(string owner, HashSet<int> before)
    {
        for (int attempt = 0; attempt < 150; attempt++)
        {
            int? found = WasmHelper.RunningIdsOf(owner).Where(id => !before.Contains(id)).Cast<int?>().FirstOrDefault();
            if (found is { } helper)
            {
                return helper;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"the helper process for {owner} was not started");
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
