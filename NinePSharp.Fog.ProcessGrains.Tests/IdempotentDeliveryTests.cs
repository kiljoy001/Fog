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

    [Fact]
    public async Task TheSupervisorDeliversOneMessagePerChildEvenIfDeliveredTwice()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            var message = new FogWaitmsgModel { Pid = 42, Message = "exit" };
            await cluster.Supervisor.DeliverWaitAsync(message);
            await cluster.Supervisor.DeliverWaitAsync(message);

            FogWaitmsgModel first = await cluster.Supervisor.WaitAsync(CancellationToken.None);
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

    private static IFogProcessGrain Grain(FogProcessCluster cluster, long pid)
        => cluster.GrainFactory.GetGrain<IFogProcessGrain>(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
