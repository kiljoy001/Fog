using System.Globalization;
using NinePSharp.Fog.Kernel;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-060 to PG-064: the affinity registry, placement, inheritance, dead owners and no fallback.</summary>
public sealed class AffinityTests
{
    [Fact]
    public async Task ARegisteredResourceResolvesToItsOwnerAndToNobodyAfterTheOwnerDies()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);

            Assert.Equal(cluster.SiloAddress(TestSilo.One), await cluster.AffinityOwnerAsync("console-1"));

            await cluster.KillSiloAsync(TestSilo.One);
            await cluster.WaitForLivenessAsync();

            Assert.Null(await cluster.WaitForAffinityOwnerAsync("console-1", TimeSpan.FromSeconds(30)));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public void TheAffinityRegistryStateIsVersioned()
    {
        Assert.Equal(1, new AffinityRegistryState().StateVersion);
        var record = new AffinityRecordModel();
        Assert.Equal((string.Empty, string.Empty, true), (record.Key, record.Silo, record.Alive));
    }

    [Fact]
    public async Task TheRegistryRefusesABlankKeyOrSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            IAffinityRegistryGrain registry = cluster.GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity");

            await Assert.ThrowsAsync<ArgumentException>(() => registry.RegisterAsync(" ", "silo"));
            await Assert.ThrowsAsync<ArgumentException>(() => registry.RegisterAsync("key", " "));
            await Assert.ThrowsAsync<ArgumentException>(() => registry.LookupAsync(" "));
            await Assert.ThrowsAsync<ArgumentException>(() => registry.OwnerAsync(" "));
            await Assert.ThrowsAsync<ArgumentException>(() => registry.ClearAsync(" "));
            await Assert.ThrowsAsync<ArgumentException>(() => registry.FailSiloAsync(" "));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task WhatTheRegistryIsToldOutlastsItsActivationAndNothingElseIsWritten()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("one", TestSilo.One);
            await cluster.RegisterAffinityAsync("two", TestSilo.Two);
            IAffinityRegistryGrain registry = cluster.GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity");
            int stored = cluster.StoredCount("affinity-registry", registry);

            await registry.ClearAsync("three");
            Assert.Empty(await cluster.FailAffinitySiloAsync(TestSilo.Three));
            Assert.Equal(stored, cluster.StoredCount("affinity-registry", registry));

            await registry.ClearAsync("one");
            await cluster.FailAffinitySiloAsync(TestSilo.Two);
            await cluster.DeactivateGrainAsync(registry);
            Assert.Null(await registry.LookupAsync("one"));
            Assert.False((await registry.LookupAsync("two"))!.Alive);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task FailingTheSameSiloTwiceReturnsTheSameKeysForTheRetry()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);

            string[] first = await cluster.FailAffinitySiloAsync(TestSilo.One);
            string[] second = await cluster.FailAffinitySiloAsync(TestSilo.One);

            Assert.Equal(new[] { "console-1" }, first);
            Assert.Equal(first, second);
            Assert.Null(await cluster.AffinityOwnerAsync("console-1"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task TheAffinityRegistrySurvivesDeactivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            AffinityRecordModel record = await cluster.RegisterAffinityAsync("console-1", TestSilo.Two);
            IAffinityRegistryGrain registry = cluster.GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity");

            await cluster.DeactivateGrainAsync(registry);

            AffinityRecordModel? read = await registry.LookupAsync("console-1");
            Assert.NotNull(read);
            Assert.Equal(record.Silo, read.Silo);
            Assert.Equal(record.Epoch, read.Epoch);
            Assert.True(read.Alive);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ClearingAResourceRemovesItsOwner()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            IAffinityRegistryGrain registry = cluster.GrainFactory.GetGrain<IAffinityRegistryGrain>("affinity");

            await registry.ClearAsync("console-1");

            Assert.Null(await registry.LookupAsync("console-1"));
            Assert.Null(await registry.OwnerAsync("console-1"));
            Assert.Empty(await cluster.FailAffinitySiloAsync(TestSilo.One));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnAffineProcessIsPlacedOnTheOwnerEvenWhenTheCallerHintsAnotherSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-2", TestSilo.Two);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-2", TestSilo.One);
            FogProcessState state = await Grain(cluster, child).GetStateAsync();

            Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
            Assert.Equal("console-2", state.Affinity);
            Assert.True(state.AffinityEpoch > 0);
            Assert.True(state.Pinned);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnAffineProcessRefusesToRunAfterItsResourceMovesToAnotherSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-1", silo: null);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            Assert.Equal(TestSilo.One, await cluster.SiloOf(child));

            await cluster.RegisterAffinityAsync("console-1", TestSilo.Two);

            SyscallException error = await Assert.ThrowsAsync<SyscallException>(
                () => cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]));

            Assert.Equal(FogProcessGrain.AffinityWrongSiloStatus, error.Message);
            await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnAffineProcessRefusesToRunAfterItsResourceEpochChangesOnTheSameSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-1", silo: null);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));

            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);

            SyscallException error = await Assert.ThrowsAsync<SyscallException>(
                () => cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]));

            Assert.Equal(FogProcessGrain.AffinityStaleStatus, error.Message);
            await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AChildSharingTheParentsResourceInheritsTheAffinityAndStaysOnTheParentsSilo()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            long parent = await cluster.SpawnAffineAsync(0, RforkFlags.Proc, "console-1", silo: null);
            long shared = await cluster.SpawnInheritingAsync(parent, RforkFlags.Proc);
            long separate = await cluster.SpawnAsync(parent, RforkFlags.Cfdg, TestSilo.Two);
            FogProcessState inherited = await Grain(cluster, shared).GetStateAsync();

            Assert.Equal(TestSilo.One, await cluster.SiloOf(parent));
            Assert.Equal(TestSilo.One, await cluster.SiloOf(shared));
            Assert.Equal("console-1", inherited.Affinity);
            Assert.True(inherited.AffinityEpoch > 0);
            Assert.Equal(TestSilo.Two, await cluster.SiloOf(separate));
            Assert.Null((await Grain(cluster, separate).GetStateAsync()).Affinity);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task KillingTheSiloThatOwnsTheResourceFailsTheDependentProcess()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-2", TestSilo.Two);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.Three);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-2", silo: null);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            await cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]);

            Assert.Equal(TestSilo.Two, await cluster.SiloOf(child));
            Assert.Equal("x", await cluster.WaitForWorkspaceAsync("once", "x", TimeSpan.FromSeconds(10)));

            await cluster.KillSiloAsync(TestSilo.Two);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));
            FogProcessState state = await Grain(cluster, child).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(string.IsNullOrEmpty(message.Message));
            Assert.Equal(ProcessPhase.Failed, state.Phase);
            Assert.True(state.Pinned);
            Assert.Equal("x", await cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ADeadOwnerGivesTheResourceANewEpochAndTheDependentHoldingTheOldOneStaysFailed()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            AffinityRecordModel first = await cluster.RegisterAffinityAsync("console-1", TestSilo.Two);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.Three);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-1", silo: null);
            FogProcessState spawned = await Grain(cluster, child).GetStateAsync();
            Assert.Equal(first.Epoch, spawned.AffinityEpoch);

            AffinityRecordModel moved = await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            Assert.True(moved.Epoch > first.Epoch);

            await cluster.KillSiloAsync(TestSilo.One);
            Waitmsg message = await cluster.WaitAsync(parent).WaitAsync(TimeSpan.FromSeconds(30));
            FogProcessState failed = await Grain(cluster, child).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(string.IsNullOrEmpty(message.Message));
            Assert.Equal(ProcessPhase.Failed, failed.Phase);
            Assert.Equal(first.Epoch, failed.AffinityEpoch);

            // A killed silo cannot be restarted here, so the resource re-registers on a surviving
            // silo. The epoch still advances, and the dependent holding the old epoch stays failed.
            AffinityRecordModel revived = await cluster.RegisterAffinityAsync("console-1", TestSilo.Two);
            FogProcessState still = await Grain(cluster, child).GetStateAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(revived.Epoch > moved.Epoch);
            Assert.Equal(ProcessPhase.Failed, still.Phase);
            Assert.Equal(first.Epoch, still.AffinityEpoch);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnUnknownResourceFailsBeforeTheImageRuns()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);

            OrleansException error = await Assert.ThrowsAsync<OrleansException>(
                () => cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "missing-console", silo: null));

            Assert.Contains("not found", error.Message, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ADeadOwnerFailsBeforePlacement()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-3", TestSilo.Three);
            await cluster.FailAffinitySiloAsync(TestSilo.Three);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);

            OrleansException error = await Assert.ThrowsAsync<OrleansException>(
                () => cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-3", silo: null));

            Assert.Contains("permission denied", error.Message, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ADeadOwnerFailsBeforeTheImageRuns()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-3", TestSilo.Three);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-3", silo: null);
            await cluster.InstallAsync(child, "/bin/spinwrite", Fixture("spinwrite.dis"));
            Assert.Equal(TestSilo.Three, await cluster.SiloOf(child));

            await cluster.FailAffinitySiloAsync(TestSilo.Three);
            SyscallException error = await Assert.ThrowsAsync<SyscallException>(
                () => cluster.ExecAsync(child, "/bin/spinwrite", ["spinwrite"]));

            Assert.Equal(FogProcessGrain.AffinityDeniedStatus, error.Message);
            await Assert.ThrowsAsync<FileNotFoundException>(() => cluster.ReadWorkspaceAsync("once"));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
