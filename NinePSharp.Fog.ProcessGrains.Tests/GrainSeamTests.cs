using System.Net;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Orleans;
using Orleans.Metadata;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>The seams between the kernel and the grains: descriptors, pipes and placement.</summary>
public sealed class GrainSeamTests
{
    [Fact]
    public void ADescriptorSinkNeedsAFactory()
    {
        Assert.Throws<ArgumentNullException>(() => new GrainDescriptorSink(null!, "fd-1"));
    }

    [Fact]
    public async Task ADescriptorSinkNeedsAGroupId()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();

        Assert.Throws<ArgumentException>(() => new GrainDescriptorSink(cluster.GrainFactory, string.Empty));
        Assert.Throws<ArgumentException>(() => new GrainDescriptorSink(cluster.GrainFactory, "   "));
        await cluster.StopAsync();
    }

    [Fact]
    public void APipeHostAndItsDeviceNeedAFactory()
    {
        Assert.Equal("grains", Assert.Throws<ArgumentNullException>(() => new GrainPipeHost(null!)).ParamName);
        Assert.Equal("grains", Assert.Throws<ArgumentNullException>(() => new GrainPipeDevice(null!)).ParamName);
    }

    [Fact]
    public async Task AFailureNotifierNeedsAMessageBeforeItLooksForItsTarget()
    {
        var notifier = new ParentFailureNotifier(Fake.Of<IGrainFactory>((method, _) => throw new NotSupportedException(method.Name)));

        Assert.Equal("message", (await Assert.ThrowsAsync<ArgumentNullException>(() => notifier.NotifyAsync(-1, null!))).ParamName);
    }

    [Fact]
    public async Task AnAdoptionAndAClearedOwnerAreEachSavedOnce()
    {
        int saves = 0;
        var supervised = new SupervisorState();
        var supervisor = new SupervisorGrain(Saved(supervised));
        await supervisor.AdoptAsync(7);
        await supervisor.AdoptAsync(7);
        Assert.Equal(7, Assert.Single(supervised.Adopted));
        Assert.Equal(1, saves);

        var owned = new AffinityRegistryState();
        owned.Owners["console"] = new AffinityRecordModel();
        var affinity = new AffinityRegistryGrain(Saved(owned));
        await affinity.ClearAsync("console");
        await affinity.ClearAsync("console");
        Assert.Empty(owned.Owners);
        Assert.Equal(2, saves);

        IPersistentState<T> Saved<T>(T value) => Fake.Of<IPersistentState<T>>((method, _) =>
        {
            if (method.Name == "get_State")
            {
                return value;
            }

            Assert.Equal("WriteStateAsync", method.Name);
            saves++;
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task APipesReaderGetsWhatIsWrittenAndThenItsEnd()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            var host = new GrainPipeHost(cluster.GrainFactory);
            var context = new ResourceOperationContext(new ResourceOperationId("session", 7), 1, "glenda");
            (ResourceOpenHandle read, ResourceOpenHandle write) = await host.CreateAsync(CancellationToken.None);

            ResourceOpenHandle opened = await host.Operations.OpenAsync(read.Resource, NinePConstants.OREAD, context, CancellationToken.None);
            Assert.Equal((read.Resource, "session/7", NinePConstants.OREAD), (opened.Resource, opened.HandleId, opened.Mode));

            Task<ReadOnlyMemory<byte>> waiting = host.Operations.ReadAsync(opened, 0, 16, CancellationToken.None).AsTask();
            Assert.Equal(5u, await host.Operations.WriteAsync(write, 0, Encoding.UTF8.GetBytes("bytes"), context, CancellationToken.None));
            Assert.Equal("bytes", Encoding.UTF8.GetString((await waiting.WaitAsync(TimeSpan.FromSeconds(20))).Span));

            await host.CloseAsync(write, CancellationToken.None);
            Assert.True((await host.Operations.ReadAsync(opened, 0, 16, CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(20))).IsEmpty);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task WhatIsWrittenJustBeforeAHangupIsReadBeforeTheEnd()
    {
        var state = new PipeGroupState();
        var pipe = Fake.Of<IPipeGrain>((method, arguments) =>
        {
            if (method.Name == "ReadinessAsync")
            {
                return Task.FromResult(state.Readiness());
            }

            byte[] read = state.Read((int)arguments[0]!).ToArray();
            if (!state.HungUp)
            {
                // The writer's last words come after this read found nothing, and it is gone before the reader asks.
                state.Write(Encoding.UTF8.GetBytes("last"));
                state.Hangup();
            }

            return Task.FromResult(read);
        });
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        Assert.Equal("last", Encoding.UTF8.GetString((await GrainPipeDevice.ReadAsync(pipe, 16, limit.Token)).Span));
        Assert.True((await GrainPipeDevice.ReadAsync(pipe, 16, limit.Token)).IsEmpty);

        state = new PipeGroupState();
        Assert.True((await GrainPipeDevice.ReadAsync(pipe, 0, limit.Token)).IsEmpty);
        Assert.Equal(4, state.Length);
    }

    [Theory]
    [InlineData(true, 2, null)]
    [InlineData(true, 3, "sys: affinity unavailable")]
    [InlineData(false, 2, "sys: affinity permission denied")]
    [InlineData(false, 3, "sys: affinity permission denied")]
    public async Task AnAffineProcessIsPlacedOnlyWithALivingOwner(bool alive, int owner, string? refusal)
    {
        SiloAddress[] silos = [Silo(1), Silo(2)];
        var record = new AffinityRecordModel { Key = "console", Silo = Silo(owner).ToString(), Alive = alive };
        var registry = Fake.Of<IAffinityRegistryGrain>((_, arguments) => Task.FromResult<AffinityRecordModel?>((string)arguments[0]! == "console" ? record : null));
        var director = new FogProcessPlacementDirector(Fake.Of<IGrainFactory>((_, _) => registry));
        var context = Fake.Of<IPlacementContext>((_, _) => silos);
        var target = new PlacementTarget(
            GrainId.Create("process", "7"),
            new Dictionary<string, object> { [FogProcessPlacementDirector.AffinityKeyContextKey] = "console" },
            GrainInterfaceType.Create("process"),
            0);

        Task<SiloAddress> placed = director.OnAddActivation(new FogProcessPlacementStrategy(), target, context);

        if (refusal is null)
        {
            Assert.Equal(Silo(owner), await placed);
        }
        else
        {
            Assert.Equal(refusal, (await Assert.ThrowsAsync<OrleansException>(() => placed)).Message);
        }
    }

    private static SiloAddress Silo(int port) => SiloAddress.New(IPAddress.Loopback, port, 1);
}
