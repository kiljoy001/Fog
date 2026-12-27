using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-074: a secret process leaves no secret in storage, logs or a wait message.</summary>
public sealed class SecretProcessTests
{
    private const string SecretArgument = "SECRET-ARGV-91f2";
    private const string SecretNote = "SECRET-NOTE-77a1";

    [Fact]
    public async Task ASiloDeathLeavesNoSecretInStorageOrLogs()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            await Grain(cluster, child).PostNoteAsync(SecretNote);
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(20)));

            FogProcessState running = await Grain(cluster, child).GetStateAsync();
            Assert.True(running.Secret);
            Assert.True(running.Pinned);

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            await AssertFailedWithoutSecret(cluster, child, message);
            AssertNoSecretInRecordings(cluster);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ASecretProcessDeactivatedOnItsOwnSiloIsFailedAndNotReRun()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.One);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            await Grain(cluster, child).PostNoteAsync(SecretNote);
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(20)));

            cluster.Loader.Reset();
            await cluster.DeactivateAsync(child);
            Assert.Equal(0, cluster.Loader.Calls);
            FogProcessState state = await Grain(cluster, child).GetStateAsync();

            Assert.Equal(ProcessPhase.Failed, state.Phase);
            Assert.Equal(FogProcessGrain.SiloLostStatus, state.TerminalStatus);
            Assert.True(state.Secret);
            Assert.True(state.Pinned);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
            AssertNoSecretInRecordings(cluster);
            ProcessRecordModel? record = await Registry(cluster).GetAsync(child);
            Assert.NotNull(record);
            Assert.Equal(string.Empty, record.Text);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ANormalProcessKeepsItsTextInTheRegistry()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);

            ProcessRecordModel? record = await Registry(cluster).GetAsync(child);

            Assert.NotNull(record);
            Assert.Equal("child", record.Text);
            Assert.False((await Grain(cluster, child).GetStateAsync()).Secret);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ANotePostedDuringASecretStateWriteSurvives()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        SharedMemoryGrainStorage.HeldWrite? held = null;
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(20)));

            held = cluster.HoldNextProcessWrite();
            Task first = Grain(cluster, child).PostNoteAsync("first-note");
            await held.Started.WaitAsync(TimeSpan.FromSeconds(20));
            Task second = Grain(cluster, child).PostNoteAsync("second-note");
            string[] during = await Grain(cluster, child).PendingNotesAsync();
            for (int attempt = 0; attempt < 200 && !during.Contains("second-note"); attempt++)
            {
                await Task.Delay(100);
                during = await Grain(cluster, child).PendingNotesAsync();
            }

            Assert.Contains("second-note", during);
            held.Release();
            await first;
            await second;

            string[] notes = await Grain(cluster, child).PendingNotesAsync();

            Assert.Contains("second-note", notes);
        }
        finally
        {
            held?.Release();
            await cluster.StopAsync();
        }
    }

    private static async Task AssertFailedWithoutSecret(FogProcessCluster cluster, long child, Waitmsg message)
    {
        FogProcessState state = await Grain(cluster, child).GetStateAsync();
        Assert.Equal(ProcessPhase.Failed, state.Phase);
        Assert.Equal(FogProcessGrain.SiloLostStatus, state.TerminalStatus);
        Assert.True(state.Secret);
        Assert.True(state.Pinned);
        Assert.False(string.IsNullOrEmpty(message.Message));
        Assert.DoesNotContain(SecretArgument, message.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretNote, message.Message, StringComparison.Ordinal);
        ProcessRecordModel? record = await Registry(cluster).GetAsync(child);
        Assert.NotNull(record);
        Assert.Equal(string.Empty, record.Text);
    }

    private static void AssertNoSecretInRecordings(FogProcessCluster cluster)
    {
        Assert.DoesNotContain(cluster.RecordedWrites, write => write.Contains(SecretArgument, StringComparison.Ordinal));
        Assert.DoesNotContain(cluster.RecordedWrites, write => write.Contains(SecretNote, StringComparison.Ordinal));
        Assert.DoesNotContain(cluster.RecordedLog, line => line.Contains(SecretArgument, StringComparison.Ordinal));
        Assert.DoesNotContain(cluster.RecordedLog, line => line.Contains(SecretNote, StringComparison.Ordinal));
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static IProcessRegistryGrain Registry(FogProcessCluster cluster)
        => cluster.GrainFactory.GetGrain<IProcessRegistryGrain>("processes");

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
