using System.Collections.Concurrent;
using System.Net;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>From a machine's death to the registries: who hears it, how often, and what is tried again.</summary>
public sealed class SiloFailureSeamTests
{
    private static readonly SiloAddress First = SiloAddress.New(IPAddress.Loopback, 1, 1);
    private static readonly SiloAddress Second = SiloAddress.New(IPAddress.Loopback, 2, 1);

    [Fact]
    public void OnlyADeadSiloIsReported()
    {
        ISiloStatusListener? listener = null;
        var oracle = Fake.Of<ISiloStatusOracle>((method, arguments) =>
        {
            if (method.Name == nameof(ISiloStatusOracle.SubscribeToSiloStatusEvents))
            {
                listener = (ISiloStatusListener)arguments[0]!;
                return true;
            }

            return First.Equals(arguments[0]) ? SiloStatus.Dead : SiloStatus.Active;
        });
        var health = new MembershipSiloHealth(oracle);
        var died = new List<SiloAddress>();
        health.SiloDied += died.Add;

        listener!.SiloStatusChangeNotification(Second, SiloStatus.ShuttingDown);
        Assert.Empty(died);
        listener.SiloStatusChangeNotification(First, SiloStatus.Dead);

        Assert.Equal(First, Assert.Single(died));
        Assert.True(health.IsDead(First));
        Assert.False(health.IsDead(Second));
        Assert.Throws<ArgumentNullException>(() => new MembershipSiloHealth(null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeadSiloFailsItsProcessesAndThoseOfTheResourcesItOwned(bool owner)
    {
        var calls = new List<string>();
        string[] keys = owner ? ["console"] : [];
        var affinity = Fake.Of<IAffinityRegistryGrain>((method, arguments) => Told($"affinity {method.Name} {arguments[0]}", Task.FromResult(keys)));
        var processes = Fake.Of<IProcessRegistryGrain>((method, arguments) =>
            Told($"processes {method.Name} {(arguments[0] is string[] named ? string.Join(',', named) : arguments[0])}", Task.CompletedTask));
        var sink = new RegistrySiloFailureSink(Fake.Of<IGrainFactory>((method, _) =>
            method.GetGenericArguments()[0] == typeof(IAffinityRegistryGrain) ? affinity : processes));

        await Assert.ThrowsAsync<ArgumentException>(() => sink.FailSiloAsync(" "));
        Assert.Empty(calls);
        await sink.FailSiloAsync("silo");

        string[] expected = ["affinity FailSiloAsync silo", "processes FailSiloAsync silo", "processes FailAffinityAsync console"];
        Assert.Equal(expected[..(owner ? 3 : 2)], calls);

        object Told(string call, Task answer)
        {
            calls.Add(call);
            return answer;
        }
    }

    [Fact]
    public async Task ACallThatFailsIsTriedAgainAtLongerAndLongerIntervals()
    {
        var health = new Health();
        var sink = new Sink(call => call < 4 ? new IOException("registry fault") : null);
        using var watcher = new SiloFailureWatcher(health, sink);
        await watcher.StartAsync(CancellationToken.None);
        await health.HeardAsync();

        health.Die(First);
        await sink.WaitForAsync(4, 400);
        await Task.Delay(200);
        await watcher.StopAsync(CancellationToken.None);

        (string Silo, TimeSpan At)[] calls = sink.Calls;
        Assert.Equal(4, calls.Length);
        Assert.All(calls, call => Assert.Equal(First.ToString(), call.Silo));
        Assert.InRange(calls[1].At - calls[0].At, TimeSpan.FromMilliseconds(80), TimeSpan.FromSeconds(4));
        Assert.InRange(calls[2].At - calls[1].At, TimeSpan.FromMilliseconds(180), TimeSpan.FromSeconds(4));
        Assert.InRange(calls[3].At - calls[2].At, TimeSpan.FromMilliseconds(380), TimeSpan.FromSeconds(4));
        Assert.Equal(0, health.Listeners);
    }

    [Fact]
    public async Task ACancelledCallIsNotTriedAgainAndTheNextSiloIsStillReported()
    {
        var health = new Health();
        var sink = new Sink(call => call == 1 ? new OperationCanceledException() : null);
        using var watcher = new SiloFailureWatcher(health, sink);
        await watcher.StartAsync(CancellationToken.None);
        await health.HeardAsync();

        health.Die(First);
        health.Die(Second);
        await sink.WaitForAsync(2);
        await watcher.StopAsync(CancellationToken.None);

        Assert.Equal([First.ToString(), Second.ToString()], sink.Calls.Select(call => call.Silo));
    }

    [Fact]
    public async Task AStopEndsTheWaitBetweenTriesAndNothingIsTriedAfterIt()
    {
        var health = new Health();
        var sink = new Sink(_ => new IOException("registry fault"));
        using var watcher = new SiloFailureWatcher(health, sink);
        await watcher.StartAsync(CancellationToken.None);
        await health.HeardAsync();

        health.Die(First);
        await sink.WaitForAsync(2);
        await watcher.StopAsync(CancellationToken.None);
        int tried = sink.Calls.Length;
        await Task.Delay(500);

        Assert.True(watcher.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(tried, sink.Calls.Length);
        Assert.Equal(0, health.Listeners);
    }

    private static async Task UntilAsync(Func<bool> condition, int attempts = 2000)
    {
        for (int attempt = 0; attempt < attempts && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class Health : ISiloHealth
    {
        public event Action<SiloAddress>? SiloDied;

        public int Listeners => SiloDied?.GetInvocationList().Length ?? 0;

        public bool IsDead(SiloAddress silo) => false;

        public void Die(SiloAddress silo) => SiloDied!.Invoke(silo);

        // A background service may begin after its start has returned.
        public Task HeardAsync() => UntilAsync(() => Listeners == 1);
    }

    private sealed class Sink(Func<int, Exception?> fault) : ISiloFailureSink
    {
        private readonly long started = TimeProvider.System.GetTimestamp();
        private readonly ConcurrentQueue<(string Silo, TimeSpan At)> calls = new();

        public (string Silo, TimeSpan At)[] Calls => calls.ToArray();

        public Task FailSiloAsync(string silo)
        {
            calls.Enqueue((silo, TimeProvider.System.GetElapsedTime(started)));
            return fault(calls.Count) is { } error ? Task.FromException(error) : Task.CompletedTask;
        }

        public Task WaitForAsync(int count, int attempts = 2000) => UntilAsync(() => calls.Count >= count, attempts);
    }
}
