using System.Globalization;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-072: the status snapshot is complete, read-only and idempotent.</summary>
public sealed class ProcessStatusTests
{
    [Fact]
    public async Task AStatusCallReportsTheProcessWithoutChangingIt()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            await cluster.RegisterAffinityAsync("console-1", TestSilo.One);
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.Two);
            long child = await cluster.SpawnAffineAsync(parent, RforkFlags.Fdg, "console-1", silo: null);
            IFogProcessGrain grain = Grain(cluster, child);
            FogProcessState state = await grain.GetStateAsync();

            FogProcessStatusModel first = await grain.GetStatusAsync();
            FogProcessStatusModel second = await grain.GetStatusAsync();
            FogProcessState after = await grain.GetStateAsync();

            Assert.Equal(state.Phase, after.Phase);
            Assert.Equal(state.TerminalStatus, after.TerminalStatus);
            Assert.Equal(state.ExecEpoch, after.ExecEpoch);

            Assert.Equal(child, first.Pid);
            Assert.Equal(parent, first.ParentPid);
            Assert.Equal(ProcessPhase.Spawned, first.Phase);
            Assert.Null(first.TerminalStatus);
            Assert.Equal(cluster.SiloAddress(TestSilo.One), first.HostSilo);
            Assert.False(string.IsNullOrEmpty(first.ActivationId));
            Assert.Equal(state.NamespaceGroupId, first.NamespaceGroupId);
            Assert.Equal(state.DescriptorGroupId, first.DescriptorGroupId);
            Assert.Equal(state.EnvironmentGroupId, first.EnvironmentGroupId);
            Assert.Equal(state.NoteGroupId, first.NoteGroupId);
            Assert.Equal("console-1", first.Affinity);
            Assert.Equal(first.HostSilo, second.HostSilo);
            Assert.Equal(first.ActivationId, second.ActivationId);
            Assert.Equal(first.Phase, second.Phase);
            Assert.Equal(first.TerminalStatus, second.TerminalStatus);

            await cluster.KillAsync(child);
            FogProcessStatusModel killed = await grain.GetStatusAsync();

            Assert.Equal(ProcessPhase.Killed, killed.Phase);
            Assert.Equal("kill", killed.TerminalStatus);
            Assert.Equal(child, killed.Pid);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));
}
