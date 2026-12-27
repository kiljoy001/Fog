using System.Globalization;
using NinePSharp.Fog.Kernel;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>What a process grain's calls leave behind: in storage, in the registry, with the parent.</summary>
public sealed class FogProcessGrainStateTests : IAsyncLifetime
{
    private FogProcessCluster cluster = null!;

    private IProcessRegistryGrain Registry => cluster.GrainFactory.GetGrain<IProcessRegistryGrain>("processes");

    /// <inheritdoc/>
    public async Task InitializeAsync() => cluster = await FogProcessCluster.StartAsync();

    /// <inheritdoc/>
    public Task DisposeAsync() => cluster.StopAsync();

    [Fact]
    public async Task AnExitIsStoredRegisteredAndTold()
    {
        (long parent, long child) = await FamilyAsync();

        await Grain(child).ExitAsync("done");

        Assert.Equal(ProcessPhase.Exited, cluster.Stored(child)!.Phase);
        ProcessRecordModel record = (await Registry.GetAsync(child))!;
        Assert.Equal(ProcessPhase.Exited, record.Phase);
        Assert.Equal("done", record.TerminalStatus);
        Assert.Contains(child, cluster.Stored(parent)!.DeliveredWaitPids);
        Assert.Equal($"child {child}: done", (await cluster.WaitAsync(parent)).Message);
    }

    [Fact]
    public async Task ARunIsRegisteredWhileItRuns()
    {
        (_, long child) = await FamilyAsync();
        await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));

        await cluster.ExecAsync(child, "/bin/spin", ["spin"]);

        ProcessRecordModel record = (await Registry.GetAsync(child))!;
        Assert.Equal((ProcessPhase.Running, 1L, "spin"), (record.Phase, record.Epoch, record.Text));
        await cluster.KillAsync(child);
    }

    [Fact]
    public async Task ASecondExitDoesNothing()
    {
        (_, long child) = await FamilyAsync();
        await Grain(child).ExitAsync("done");
        int stored = cluster.StoredCount(child);

        await Grain(child).ExitAsync("again");

        Assert.Equal(stored, cluster.StoredCount(child));
        Assert.Equal("done", (await Grain(child).GetStateAsync()).TerminalStatus);
    }

    [Fact]
    public async Task ALostSiloFailsOnlyTheRunItHeld()
    {
        (_, long child) = await FamilyAsync();

        await Grain(child).FailFromSiloAsync(7);
        Assert.Equal(ProcessPhase.Spawned, (await Grain(child).GetStateAsync()).Phase);

        await Grain(child).FailFromSiloAsync(0);
        Assert.Equal(ProcessPhase.Failed, cluster.Stored(child)!.Phase);
        Assert.Equal(FogProcessGrain.SiloLostStatus, cluster.Stored(child)!.TerminalStatus);

        int stored = cluster.StoredCount(child);
        await Grain(child).FailFromSiloAsync(0);
        Assert.Equal(stored, cluster.StoredCount(child));
    }

    [Fact]
    public async Task ANewParentIsStoredUntilTheProcessEnds()
    {
        (_, long child) = await FamilyAsync();

        await Grain(child).ReparentAsync(-1);
        Assert.Equal(-1, cluster.Stored(child)!.ParentPid);

        await Grain(child).ExitAsync("done");
        await Grain(child).ReparentAsync(5);
        Assert.Equal(-1, (await Grain(child).GetStateAsync()).ParentPid);
    }

    [Fact]
    public async Task AProcessNotSpawnedRefusesEveryCall()
    {
        IFogProcessGrain nobody = Grain(900_001);

        await RefusedAsync(() => nobody.FailFromSiloAsync(0));
        await RefusedAsync(() => nobody.ReparentAsync(1));
        await RefusedAsync(() => nobody.OpenAtAsync("/n", 1, 3));
        await RefusedAsync(() => nobody.OpenDirectoryAtAsync("/n", 3));
        await RefusedAsync(() => nobody.ExistsAsync("/n"));
        Assert.False(await nobody.HasProcEntryAsync());
        Assert.True(await nobody.IsRunCompleteAsync());

        static async Task RefusedAsync(Func<Task> call)
            => Assert.Equal("the process has not been spawned", (await Assert.ThrowsAsync<InvalidOperationException>(call)).Message);
    }

    [Fact]
    public async Task AProcessWithoutItsActivationRunsAndOpensNothing()
    {
        (_, long child) = await FamilyAsync();
        await cluster.DeactivateAsync(child);

        FogStartResultModel started = await Grain(child).StartAsync("/bin/x", [1], ["x"]);
        InvalidOperationException opened = await Assert.ThrowsAsync<InvalidOperationException>(() => Grain(child).OpenAtAsync("/n", 1, 3));

        Assert.False(started.Started);
        Assert.Equal("the process has not been activated", started.Error);
        Assert.Equal("the process has not been activated", opened.Message);
        Assert.Contains(cluster.RecordedLog, line => line.Contains($"fog process {child} deactivating", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProcessKilledWhileItsImageLoadsDoesNotRun()
    {
        (_, long child) = await FamilyAsync();
        Task<FogStartResultModel> start = Grain(child).StartAsync("/bin/held", Fixture("spin.dis"), ["held"]);
        await cluster.Loader.WaitForHeldAsync().WaitAsync(TimeSpan.FromSeconds(20));

        await Grain(child).KillAsync("kill");
        cluster.Loader.ReleaseHeld();
        FogStartResultModel started = await start.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(started.Started);
        Assert.Equal("the process has ended", started.Error);
    }

    [Fact]
    public async Task OnlyADirectoryOpensAsOneAndNoDescriptorIsLeftOver()
    {
        await cluster.SeedAsync("report", "daily");
        long pid = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        await cluster.BindAsync(pid, "/n/shared", "/n/shared");
        IDescriptorGroupGrain group = cluster.GrainFactory.GetGrain<IDescriptorGroupGrain>((await Grain(pid).GetStateAsync()).DescriptorGroupId);

        Assert.False(await Grain(pid).OpenAtAsync("/n/shared/nothing", 1, 3));
        Assert.False(await Grain(pid).OpenDirectoryAtAsync("/n/shared/nothing", 3));
        Assert.False(await Grain(pid).OpenDirectoryAtAsync("/n/shared/report", 3));
        Assert.Empty(await group.SnapshotAsync());

        Assert.True(await Grain(pid).OpenDirectoryAtAsync("/n/shared", 7));
        Assert.Equal(7, Assert.Single(await group.SnapshotAsync()).Number);
    }

    [Fact]
    public async Task ANormalProcessKeepsItsArgumentsAndNotesInItsState()
    {
        (_, long child) = await FamilyAsync();
        await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
        await cluster.ExecAsync(child, "/bin/spin", ["spin", "word"]);
        await Grain(child).PostNoteAsync("alarm");

        Assert.Equal(["spin", "word"], cluster.Stored(child)!.Argv);
        Assert.Contains("alarm", await Grain(child).PendingNotesAsync());
        await cluster.KillAsync(child);
        Assert.Equal(ProcessPhase.Killed, cluster.Stored(child)!.Phase);
    }

    [Theory]
    [InlineData("cat")]
    [InlineData("spin")]
    public async Task AKillEndsAProgramWhateverItWaitsOn(string program)
    {
        (_, long child) = await FamilyAsync();
        await cluster.InstallAsync(child, "/bin/" + program, Fixture(program + ".dis"));
        await cluster.ExecAsync(child, "/bin/" + program, [program]);
        await Task.Delay(300);

        FogWaitmsgModel told = await Grain(child).KillAsync("kill").WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal($"{program} {child}: kill", told.Message);
        Assert.Equal(ProcessPhase.Killed, cluster.Stored(child)!.Phase);
        Assert.False(await Grain(child).HasProcEntryAsync());
    }

    [Fact]
    public async Task ASecretProcessGivenANoteToDieByKeepsItOutOfItsState()
    {
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.One);

        await Grain(child).KillAsync("alarm");

        Assert.Empty(cluster.Stored(child)!.Notes);
        Assert.Contains("alarm", await Grain(child).PendingNotesAsync());
    }

    [Fact]
    public async Task ARunningSecretProcessPutAwayIsFailedBeforeItIsAskedForAgain()
    {
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.One);
        await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
        await cluster.ExecAsync(child, "/bin/spin", ["spin"]);

        await cluster.DeactivateAsync(child);

        Assert.Equal($"spin {child}: {FogProcessGrain.SiloLostStatus}", (await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(20))).Message);
        Assert.Equal(ProcessPhase.Failed, cluster.Stored(child)!.Phase);
        Assert.Equal(ProcessPhase.Failed, (await Registry.GetAsync(child))!.Phase);
    }

    [Fact]
    public async Task ASecretProcessThatNeverRanFailsWhenItComesBack()
    {
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnSecretAsync(parent, RforkFlags.Fdg, TestSilo.One);
        await cluster.DeactivateAsync(child);
        Assert.Equal(ProcessPhase.Spawned, cluster.Stored(child)!.Phase);

        Assert.Equal(ProcessPhase.Failed, (await Grain(child).GetStateAsync()).Phase);

        Assert.Equal(FogProcessGrain.SiloLostStatus, cluster.Stored(child)!.TerminalStatus);
        Assert.Equal(ProcessPhase.Failed, (await Registry.GetAsync(child))!.Phase);
        Assert.Contains(child, cluster.Stored(parent)!.DeliveredWaitPids);
        Assert.Equal($"child {child}: {FogProcessGrain.SiloLostStatus}", (await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(20))).Message);

        int stored = cluster.StoredCount(child);
        await cluster.DeactivateAsync(child);
        Assert.Equal(ProcessPhase.Failed, (await Grain(child).GetStateAsync()).Phase);
        Assert.Equal(stored, cluster.StoredCount(child));
    }

    [Fact]
    public async Task ARunLostWithItsMachineIsFailedThoughNobodySaidSo()
    {
        (_, long child) = await FamilyAsync();
        await cluster.InstallAsync(child, "/bin/spin", Fixture("spin.dis"));
        await cluster.ExecAsync(child, "/bin/spin", ["spin"]);
        FogProcessState running = cluster.Stored(child)!;
        Assert.Equal(ProcessPhase.Running, running.Phase);
        await cluster.DeactivateAsync(child);
        cluster.Store(child, running);

        FogProcessState state = await Grain(child).GetStateAsync();

        Assert.Equal(ProcessPhase.Failed, state.Phase);
        Assert.Equal(FogProcessGrain.SiloLostStatus, state.TerminalStatus);
        Assert.Equal(ProcessPhase.Failed, cluster.Stored(child)!.Phase);
    }

    [Fact]
    public async Task ASharedTablesPipesAreNotOpenedAgainForTheNextProgram()
    {
        (_, long first) = await FamilyAsync();
        await cluster.InstallAsync(first, "/bin/spin", Fixture("spin.dis"));
        await cluster.ExecAsync(first, "/bin/spin", ["spin"]);
        IDescriptorGroupGrain group = cluster.GrainFactory.GetGrain<IDescriptorGroupGrain>((await Grain(first).GetStateAsync()).DescriptorGroupId);
        Assert.Contains(await group.SnapshotAsync(), slot => string.IsNullOrEmpty(slot.Path));

        long second = await cluster.SpawnAsync(first, RforkFlags.Proc, TestSilo.One);
        FogStartResultModel started = await Grain(second).StartAsync("/bin/spin", Fixture("spin.dis"), ["spin"]);

        Assert.True(started.Started, started.Error);
        await cluster.KillAsync(second);
        await cluster.KillAsync(first);
    }

    [Fact]
    public async Task AnAffineProcessNeedsItsResourceKnownAliveAndHere()
    {
        Assert.Equal(FogProcessGrain.AffinityNotFoundStatus, await SpawnErrorAsync("nowhere", TestSilo.One));

        await cluster.RegisterAffinityAsync("two", TestSilo.Two);
        Assert.Equal(FogProcessGrain.AffinityWrongSiloStatus, await SpawnErrorAsync("two", TestSilo.One));

        await cluster.FailAffinitySiloAsync(TestSilo.Two);
        Assert.Equal(FogProcessGrain.AffinityDeniedStatus, await SpawnErrorAsync("two", TestSilo.One));
    }

    [Fact]
    public async Task AnAffineProcessWhoseResourceIsClearedCannotExec()
    {
        await cluster.RegisterAffinityAsync("one", TestSilo.One);
        long pid = await cluster.SpawnAffineAsync(0, RforkFlags.Proc, "one", silo: null);
        await cluster.GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity").ClearAsync("one");

        OrleansException refused = await Assert.ThrowsAsync<OrleansException>(() => Grain(pid).ExecAsync("/bin/x", ["x"]));

        Assert.Equal(FogProcessGrain.AffinityNotFoundStatus, refused.Message);
    }

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private IFogProcessGrain Grain(long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    private async Task<(long Parent, long Child)> FamilyAsync()
    {
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        return (parent, await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.One));
    }

    // Spawned as a caller would who does not say where the resource is.
    private async Task<string> SpawnErrorAsync(string affinity, TestSilo silo)
    {
        long pid = await cluster.ReservePidAsync();
        RequestContext.Set(IPlacementDirector.PlacementHintKey, cluster.AddressOf(silo));
        try
        {
            OrleansException refused = await Assert.ThrowsAsync<OrleansException>(() => Grain(pid).SpawnAsync(new FogProcessSpawnModel
            {
                User = "glenda",
                Text = "child",
                NamespaceGroupId = "none",
                DescriptorGroupId = "none",
                EnvironmentGroupId = "none",
                RootProvider = "fog-root",
                RootDevice = "root",
                RootPath = 1,
                Affinity = affinity,
            }));
            return refused.Message;
        }
        finally
        {
            RequestContext.Clear();
        }
    }
}
