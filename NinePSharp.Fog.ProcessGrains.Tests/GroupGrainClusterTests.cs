using System.Globalization;
using System.Text;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.ProcessGrains;
using NinePSharp.Namespaces.Orleans;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Stage 4 group grains on the three-silo cluster, plus note and deactivation coverage.</summary>
public sealed class GroupGrainClusterTests
{
    [Fact]
    public async Task GroupGrainsRoundTripOnTheCluster()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        string key = Guid.NewGuid().ToString("N");
        IDescriptorGroupGrain descriptor = cluster.GrainFactory.GetGrain<IDescriptorGroupGrain>(key);
        DescriptorSlotModel slot = await descriptor.InstallAsync("file:/tmp/a", closeOnExec: false);
        Assert.Equal(0, slot.Number);
        Assert.Equal("file:/tmp/a", (await descriptor.GetAsync(slot.Number))!.Handle);
        Assert.Single(await descriptor.SnapshotAsync());
        Assert.Equal(1, await descriptor.DuplicateAsync(slot.Number, -1));
        await descriptor.CloseAsync(slot.Number);
        Assert.Null(await descriptor.GetAsync(slot.Number));
        SyscallException closed = await Assert.ThrowsAsync<SyscallException>(() => descriptor.DuplicateAsync(slot.Number, -1));
        Assert.Equal("bad file descriptor", closed.Message);

        IEnvironmentGroupGrain environment = cluster.GrainFactory.GetGrain<IEnvironmentGroupGrain>(key);
        await environment.SetAsync("region", "north");
        Assert.Equal("north", await environment.GetAsync("region"));
        Assert.Equal("north", (await environment.SnapshotAsync())["region"]);
        await environment.UnsetAsync("region");
        Assert.Null(await environment.GetAsync("region"));

        IPipeGrain pipe = cluster.GrainFactory.GetGrain<IPipeGrain>(key);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes("hello"));
        Assert.Equal("hello", Encoding.UTF8.GetString(await pipe.ReadAsync(5)));
        await pipe.HangupAsync();
        Assert.True((await pipe.ReadinessAsync()).HungUp);

        INoteGroupGrain note = cluster.GrainFactory.GetGrain<INoteGroupGrain>(key);
        await note.AddAsync(1);
        await note.AddAsync(2);
        Assert.Equal(new long[] { 2 }, await note.PostAsync(1, "alarm"));
        await note.RemoveAsync(2);
        Assert.Equal(new long[] { 1 }, await note.MembersAsync());

        await cluster.StopAsync();
    }

    [Fact]
    public async Task PostNoteAndDeactivationAreRecorded()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(child.ToString(CultureInfo.InvariantCulture));
        await grain.ExecAsync("/bin/sleep", ["sleep"]);

        await grain.PostNoteAsync("alarm");
        FogProcessState noted = await grain.GetStateAsync();
        Assert.Equal(ProcessPhase.Running, noted.Phase);
        Assert.Contains("alarm", noted.Notes);

        await cluster.DeactivateAsync(child);
        FogProcessState failed = await grain.GetStateAsync();
        Assert.Equal(ProcessPhase.Failed, failed.Phase);
        Assert.Equal("sys: deactivated", failed.TerminalStatus);

        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawningTheSameGrainTwiceIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        IFogProcessGrain grain = cluster.GrainFactory.GetGrain<IFogProcessGrain>(parent.ToString(CultureInfo.InvariantCulture));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => grain.SpawnAsync(new FogProcessSpawnModel()));

        Assert.Equal("the process has already been spawned", error.Message);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnWithoutAPlacementHintUsesACompatibleSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();

        long parent = await cluster.SpawnUnplacedAsync(0, RforkFlags.Proc);
        TestSilo silo = await cluster.SiloOf(parent);

        Assert.True(Enum.IsDefined(silo));
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ExecAfterExitIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = Grain(cluster, child);
        await grain.ExecAsync("/bin/true", ["true"]);
        await grain.ExitAsync(string.Empty);

        await grain.ExecAsync("/bin/sleep", ["sleep"]);

        FogProcessState state = await grain.GetStateAsync();
        Assert.Equal(ProcessPhase.Exited, state.Phase);
        Assert.Equal(1, state.ExecEpoch);
        await grain.ExitAsync("again");
        Assert.Equal(string.Empty, (await grain.GetStateAsync()).TerminalStatus);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task KillWithANonTerminalNoteReturnsAnEmptyMessage()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain grain = Grain(cluster, child);

        FogWaitmsgModel message = await grain.KillAsync("alarm");

        Assert.Equal(string.Empty, message.Message);
        FogProcessState state = await grain.GetStateAsync();
        Assert.Equal(ProcessPhase.Spawned, state.Phase);
        Assert.Contains("alarm", state.Notes);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task PersistedStateSurvivesDeactivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long adopted = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.DeactivateAsync(parent);
        FogProcessState afterAdopt = await Grain(cluster, parent).GetStateAsync();
        Assert.Equal(1, afterAdopt.ChildCount);

        long killed = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        Waitmsg killMessage = await cluster.KillAsync(killed);
        Waitmsg waitMessage = await cluster.WaitAsync(parent);
        Assert.Equal(killMessage.Message, waitMessage.Message);
        await cluster.DeactivateAsync(parent);
        FogProcessState afterWait = await Grain(cluster, parent).GetStateAsync();
        Assert.Equal(1, afterWait.ChildCount);
        await cluster.DeactivateAsync(killed);
        FogProcessState afterKill = await Grain(cluster, killed).GetStateAsync();
        Assert.Equal(ProcessPhase.Killed, afterKill.Phase);

        long noted = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await Grain(cluster, noted).PostNoteAsync("alarm");
        await cluster.DeactivateAsync(noted);
        FogProcessState afterNote = await Grain(cluster, noted).GetStateAsync();
        Assert.Contains("alarm", afterNote.Notes);

        long exited = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await Grain(cluster, exited).ExecAsync("/bin/true", ["true"]);
        await Grain(cluster, exited).ExitAsync(string.Empty);
        await cluster.DeactivateAsync(exited);
        FogProcessState afterExit = await Grain(cluster, exited).GetStateAsync();
        Assert.Equal(ProcessPhase.Exited, afterExit.Phase);

        long spawned = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        await cluster.DeactivateAsync(spawned);
        FogProcessState afterSpawn = await Grain(cluster, spawned).GetStateAsync();
        Assert.Equal(spawned, afterSpawn.Pid);
        Assert.Equal(ProcessPhase.Spawned, afterSpawn.Phase);

        await cluster.StopAsync();
    }

    [Fact]
    public async Task PidAllocatorSurvivesDeactivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long first = await cluster.ReservePidAsync();

        await cluster.DeactivatePidAllocatorAsync();
        long second = await cluster.ReservePidAsync();

        Assert.Equal(first + 1, second);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task ActivatingAndDeactivatingAnUnspawnedGrainIsSafe()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long pid = await cluster.ReservePidAsync();
        IFogProcessGrain grain = Grain(cluster, pid);
        await grain.GetStateAsync();

        await cluster.DeactivateAsync(pid);

        await cluster.StopAsync();
    }

    [Fact]
    public async Task UnspawnedOperationsAreRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long pid = await cluster.ReservePidAsync();
        IFogProcessGrain grain = Grain(cluster, pid);

        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.ExecAsync("/bin/true", ["true"]));
        InvalidOperationException unspawned = await Assert.ThrowsAsync<InvalidOperationException>(() => grain.WaitAsync(CancellationToken.None));
        Assert.Equal("the process has not been spawned", unspawned.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.KillAsync("kill"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.PostNoteAsync("alarm"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.AdoptAsync(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.ExitAsync(string.Empty));
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.DeliverWaitAsync(new FogWaitmsgModel()));

        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnOnPidZeroIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        IFogProcessGrain grain = Grain(cluster, 0);

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => grain.SpawnAsync(new FogProcessSpawnModel()));

        Assert.StartsWith("a process grain is keyed by a positive PID", error.Message, StringComparison.Ordinal);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnOnANonNumericKeyIsRefused()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        IFogProcessGrain grain = cluster.GrainFactory.GetGrain<IFogProcessGrain>("not-a-pid");

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => grain.SpawnAsync(new FogProcessSpawnModel()));

        Assert.StartsWith("a process grain is keyed by a positive PID", error.Message, StringComparison.Ordinal);
        await cluster.StopAsync();
    }

    [Fact]
    public async Task SpawnRejectsANullRequest()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long pid = await cluster.ReservePidAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Grain(cluster, pid).SpawnAsync(null!));

        await cluster.StopAsync();
    }

    [Fact]
    public async Task ExitAfterExitDoesNotNotifyTheParentAgain()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
        long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
        IFogProcessGrain childGrain = Grain(cluster, child);
        await childGrain.ExecAsync("/bin/true", ["true"]);
        await childGrain.ExitAsync(string.Empty);
        Waitmsg first = await cluster.WaitAsync(parent);
        Assert.Equal(child, first.Pid);

        await Grain(cluster, parent).AdoptAsync(999999);
        await Grain(cluster, child).ExitAsync("again");
        using var cancelled = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Grain(cluster, parent).WaitAsync(cancelled.Token));
        await cluster.StopAsync();
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));
}
