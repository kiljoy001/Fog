using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>At-least-once failure delivery must still produce one wait per child.</summary>
public sealed class IdempotentDeliveryTests
{
    [Fact]
    public async Task AParentDeliversOneMessagePerChildEvenIfDeliveredTwice()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long first = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            long second = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            IFogProcessGrain grain = Grain(cluster, parent);
            var firstMessage = new FogWaitmsgModel { Pid = first, Message = "one" };
            await grain.DeliverWaitAsync(firstMessage);
            await grain.DeliverWaitAsync(firstMessage);
            await grain.DeliverWaitAsync(new FogWaitmsgModel { Pid = second, Message = "two" });

            Waitmsg firstWait = await cluster.WaitAsync(parent);
            Waitmsg secondWait = await cluster.WaitAsync(parent);

            Assert.Equal("one", firstWait.Message);
            Assert.Equal("two", secondWait.Message);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitOutlastsTheTimeOtherCallsAreGiven(bool supervisor)
    {
        FogProcessCluster cluster = await FogProcessCluster.StartWithShortClientCallsAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            Task<FogWaitmsgModel> wait = supervisor
                ? cluster.Supervisor.WaitAsync(CancellationToken.None)
                : Grain(cluster, parent).WaitAsync(CancellationToken.None);
            await Task.Delay(TimeSpan.FromSeconds(7));

            var message = new FogWaitmsgModel { Pid = child, Message = "late" };
            await (supervisor ? cluster.Supervisor.DeliverWaitAsync(message) : Grain(cluster, parent).DeliverWaitAsync(message));

            Assert.Equal("late", (await wait.WaitAsync(TimeSpan.FromSeconds(20))).Message);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task TheSupervisorDeliversOneMessagePerChildEvenIfDeliveredTwice()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            var message = new FogWaitmsgModel { Pid = 42, Message = "exit" };
            await cluster.Supervisor.DeliverWaitAsync(message);
            await cluster.Supervisor.DeliverWaitAsync(message);

            FogWaitmsgModel first = await cluster.Supervisor.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
            using var cancellation = new CancellationTokenSource();
            Task<FogWaitmsgModel> second = cluster.Supervisor.WaitAsync(cancellation.Token);
            Task finished = await Task.WhenAny(second, Task.Delay(500));

            Assert.Equal("exit", first.Message);
            Assert.NotSame(second, finished);
            cancellation.Cancel();
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task ALostChildIsToldToItsParentOrToTheSupervisor()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long child = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            var notifier = new ParentFailureNotifier(cluster.GrainFactory);

            await notifier.NotifyAsync(parent, new FogWaitmsgModel { Pid = child, Message = "to the parent" });
            await notifier.NotifyAsync(-1, new FogWaitmsgModel { Pid = 42, Message = "to the supervisor" });

            Assert.Equal("to the parent", (await cluster.WaitAsync(parent)).Message);
            Assert.Equal("to the supervisor", (await cluster.Supervisor.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20))).Message);
            await Assert.ThrowsAsync<ArgumentNullException>(() => notifier.NotifyAsync(-1, null!));
            await Assert.ThrowsAsync<ArgumentNullException>(() => cluster.Supervisor.DeliverWaitAsync(null!));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnExitNotYetWaitedForOutlastsTheParentsActivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            long parent = await cluster.SpawnAsync(0, RforkFlags.Proc, TestSilo.One);
            long first = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            long second = await cluster.SpawnAsync(parent, RforkFlags.Fdg, TestSilo.Two);
            await Grain(cluster, first).ExitAsync("one");
            await Grain(cluster, second).ExitAsync("two");

            await cluster.DeactivateAsync(parent);
            Waitmsg firstWait = await cluster.WaitAsync(parent);
            await cluster.DeactivateAsync(parent);
            Waitmsg secondWait = await cluster.WaitAsync(parent);
            await cluster.DeactivateAsync(parent);
            SyscallException none = await Assert.ThrowsAsync<SyscallException>(() => cluster.WaitAsync(parent));

            Assert.Equal((first, $"child {first}: one"), (firstWait.Pid, firstWait.Message));
            Assert.Equal((second, $"child {second}: two"), (secondWait.Pid, secondWait.Message));
            Assert.Equal("no child", none.Message);
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    [Fact]
    public async Task AnExitNotYetWaitedForOutlastsTheSupervisorsActivation()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            ISupervisorGrain supervisor = cluster.Supervisor;
            await supervisor.AdoptAsync(41);
            await supervisor.DeliverWaitAsync(new FogWaitmsgModel { Pid = 41, Message = "one" });
            await supervisor.DeliverWaitAsync(new FogWaitmsgModel { Pid = 42, Message = "two" });

            await cluster.DeactivateGrainAsync(supervisor);
            FogWaitmsgModel first = await supervisor.WaitAsync(limit.Token);
            await cluster.DeactivateGrainAsync(supervisor);
            FogWaitmsgModel second = await supervisor.WaitAsync(limit.Token);

            Assert.Equal((41, "one"), (first.Pid, first.Message));
            Assert.Equal((42, "two"), (second.Pid, second.Message));
            Assert.Equal(41, Assert.Single(await supervisor.AdoptedAsync()));
        }
        finally
        {
            await cluster.StopAsync();
        }
    }

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
