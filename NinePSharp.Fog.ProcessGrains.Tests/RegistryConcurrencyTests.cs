using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>The reentrant registry keeps every record and pending delivery under concurrent calls.</summary>
public sealed class RegistryConcurrencyTests
{
    [Fact]
    public void TheRegistryStateCarriesAVersion()
    {
        Assert.Equal(1, new ProcessRegistryState().StateVersion);
    }

    [Fact]
    public async Task RegisterCompleteAndFailDoNotLoseRecordsOrPendingDeliveries()
    {
        FogProcessCluster cluster = await FogProcessCluster.StartAsync();
        try
        {
            string key = "concurrent-" + Guid.NewGuid().ToString("N");
            IProcessRegistryGrain registry = cluster.GrainFactory.GetGrain<IProcessRegistryGrain>(key);
            await registry.RegisterAsync(new ProcessRecordModel
            {
                Pid = 9999,
                ParentPid = 0,
                HostSilo = "alive",
                Epoch = 1,
                Phase = ProcessPhase.Running,
                Text = "parent",
            });
            for (int i = 0; i < 20; i++)
            {
                await registry.RegisterAsync(new ProcessRecordModel
                {
                    Pid = i,
                    ParentPid = 9999,
                    HostSilo = "dead",
                    Epoch = 1,
                    Phase = ProcessPhase.Running,
                    Text = "p",
                });
            }

            var calls = new List<Task>();
            for (int i = 0; i < 20; i++)
            {
                int pid = 100 + i;
                calls.Add(registry.RegisterAsync(new ProcessRecordModel
                {
                    Pid = pid,
                    ParentPid = 9999,
                    HostSilo = "dead",
                    Epoch = 1,
                    Phase = ProcessPhase.Running,
                    Text = "p",
                }));
            }

            for (int i = 0; i < 10; i++)
            {
                calls.Add(registry.CompleteAsync(i, ProcessPhase.Exited, string.Empty));
            }

            calls.Add(registry.FailSiloAsync("dead"));
            await Task.WhenAll(calls);
            await registry.FailSiloAsync("dead");

            for (int i = 0; i < 20; i++)
            {
                ProcessRecordModel? record = await registry.GetAsync(i);
                Assert.NotNull(record);
                Assert.True(record.Phase is ProcessPhase.Exited or ProcessPhase.Failed);
            }

            for (int i = 100; i < 120; i++)
            {
                ProcessRecordModel? record = await registry.GetAsync(i);
                Assert.NotNull(record);
                Assert.Equal(ProcessPhase.Failed, record.Phase);
            }

            Assert.NotEmpty(await registry.PendingAsync());
        }
        finally
        {
            await cluster.StopAsync();
        }
    }
}
