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
            SharedMemoryGrainStorage.ClearRecorded();
            RecordingLoggerProvider.Clear();
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            await Grain(cluster, child).PostNoteAsync(SecretNote);
            await Task.Delay(300);

            FogProcessState running = await Grain(cluster, child).GetStateAsync();
            Assert.True(running.Secret);
            Assert.True(running.Pinned);

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));

            AssertFailedWithoutSecret(cluster, child, message);
            AssertNoSecretInRecordings();
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            SharedMemoryGrainStorage.ClearRecorded();
            RecordingLoggerProvider.Clear();
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ASecretProcessDeactivatedOnItsOwnSiloIsFailedAndNotReRun()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            SharedMemoryGrainStorage.ClearRecorded();
            RecordingLoggerProvider.Clear();
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.One);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            await Grain(cluster, child).PostNoteAsync(SecretNote);
            await Task.Delay(300);

            CountingLoader.Reset();
            await cluster.DeactivateAsync(child);
            Assert.Equal(0, CountingLoader.Calls);
            FogProcessState state = await Grain(cluster, child).GetStateAsync();

            Assert.Equal(ProcessPhase.Failed, state.Phase);
            Assert.Equal(FogProcessGrain.SiloLostStatus, state.TerminalStatus);
            Assert.True(state.Secret);
            Assert.True(state.Pinned);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
            AssertNoSecretInRecordings();
            ProcessRecordModel? record = await Registry(cluster).GetAsync(child);
            Assert.NotNull(record);
            Assert.Equal(string.Empty, record.Text);
        }
        finally
        {
            SharedMemoryGrainStorage.ClearRecorded();
            RecordingLoggerProvider.Clear();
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
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite", SecretArgument]);
            await Task.Delay(200);

            SharedMemoryGrainStorage.PauseNextProcessWrite();
            Task first = Grain(cluster, child).PostNoteAsync("first-note");
            await SharedMemoryGrainStorage.WaitForWriteStartedAsync();
            Task second = Grain(cluster, child).PostNoteAsync("second-note");
            await Task.Delay(100);
            string[] during = await Grain(cluster, child).PendingNotesAsync();
            Assert.Contains("second-note", during);
            SharedMemoryGrainStorage.ReleaseWrite();
            await first;
            await second;

            string[] notes = await Grain(cluster, child).PendingNotesAsync();

            Assert.Contains("second-note", notes);
        }
        finally
        {
            SharedMemoryGrainStorage.ReleaseWrite();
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

    private static void AssertNoSecretInRecordings()
    {
        Assert.DoesNotContain(SharedMemoryGrainStorage.Recorded(), write => write.Contains(SecretArgument, StringComparison.Ordinal));
        Assert.DoesNotContain(SharedMemoryGrainStorage.Recorded(), write => write.Contains(SecretNote, StringComparison.Ordinal));
        Assert.DoesNotContain(RecordingLoggerProvider.Recorded(), line => line.Contains(SecretArgument, StringComparison.Ordinal));
        Assert.DoesNotContain(RecordingLoggerProvider.Recorded(), line => line.Contains(SecretNote, StringComparison.Ordinal));
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static IProcessRegistryGrain Registry(FogProcessCluster cluster)
        => cluster.GrainFactory.GetGrain<IProcessRegistryGrain>("processes");

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
