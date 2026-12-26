using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

/// <summary>
/// Real Orleans silos, each a host of its own on loopback tcp, clustered on Fog's membership
/// table kept on the data node's gefs: they find each other, a client finds them through the
/// table's gateways, a silo that leaves is marked dead, and a silo the operator did not admit
/// does not join.
/// </summary>
[Collection(nameof(FogClusterTests))]
public sealed class FogClusterTests
{
    private static readonly FogMembershipOptions Options = new("fog-cluster-test", "cluster-test", TimeSpan.FromSeconds(1));

    // Long enough for a silo to join, short enough that a cluster which never forms fails the
    // test well inside the mutation run's timeout rather than outlasting it.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task SilosOnTheDataNodesTableFormOneClusterAndAClientFindsIt()
    {
        var fatal = new RecordingFatalErrorHandler();
        await using var node = new GefsDataNode();
        (int Silo, int Gateway)[] ports = [Free(), Free(), Free()];
        var admissions = Admit(ports[0], ports[1]);

        IHost first = Silo(await node.SlotsAsync(), admissions, ports[0], fatal);
        await using var firstTeardown = new Teardown(first);
        await Within(first.StartAsync);
        ClusterOptions cluster = first.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ClusterOptions>>().Value;
        Assert.Equal((Options.ServiceId, Options.ClusterId), (cluster.ServiceId, cluster.ClusterId));
        IHost second = Silo(await node.SlotsAsync(), admissions, ports[1], fatal);
        await using var secondTeardown = new Teardown(second);
        await Within(second.StartAsync);

        IHost client = Client(await node.SlotsAsync(), admissions);
        await using var clientTeardown = new Teardown(client);
        await Within(client.StartAsync);
        IManagementGrain management = client.Services.GetRequiredService<IClusterClient>().GetGrain<IManagementGrain>(0);
        Dictionary<SiloAddress, SiloStatus> hosts = await Eventually(() => management.GetHosts(onlyActive: true), seen => seen.Count == 2);
        Assert.Equal(
            ports.Take(2).Select(port => port.Silo).Order(),
            hosts.Keys.Select(address => address.Endpoint.Port).Order());

        // The table on the data node says so too.
        var table = new FogMembershipTable(new FogMembershipFileExecutor(await node.SlotsAsync(), Options), admissions, Options);
        await Within(_ => table.InitializeMembershipTable(false));
        MembershipTableData data = await Within(_ => table.ReadAll());
        Assert.Equal(2, data.Members.Count(member => member.Item1.Status == SiloStatus.Active));
        Assert.All(data.Members, member => Assert.True(member.Item1.ProxyPort != 0));

        // A silo that shuts down leaves the table dead, and the cluster goes on with the other.
        await Within(second.StopAsync);
        await Eventually(() => management.GetHosts(onlyActive: true), seen => seen.Count == 1);
        data = await Within(_ => table.ReadAll());
        Assert.Equal(SiloStatus.Dead, data.Members.Single(member => member.Item1.SiloAddress.Endpoint.Port == ports[1].Silo).Item1.Status);

        await Within(client.StopAsync);
        await Within(first.StopAsync);
        Assert.Empty(fatal.Errors);
    }

    [Fact]
    public async Task ASiloTheOperatorDidNotAdmitDoesNotJoin()
    {
        var fatal = new RecordingFatalErrorHandler();
        await using var node = new GefsDataNode();
        (int Silo, int Gateway)[] ports = [Free(), Free()];
        var admissions = Admit(ports[0]);

        IHost admitted = Silo(await node.SlotsAsync(), admissions, ports[0], fatal);
        await using var admittedTeardown = new Teardown(admitted);
        await Within(admitted.StartAsync);
        IHost stranger = Silo(await node.SlotsAsync(), admissions, ports[1], fatal);
        await using var strangerTeardown = new Teardown(stranger);
        await Assert.ThrowsAnyAsync<Exception>(() => Within(stranger.StartAsync));

        var table = new FogMembershipTable(new FogMembershipFileExecutor(await node.SlotsAsync(), Options), admissions, Options);
        await Within(_ => table.InitializeMembershipTable(false));
        MembershipTableData data = await Within(_ => table.ReadAll());
        Assert.DoesNotContain(data.Members, member => member.Item1.SiloAddress.Endpoint.Port == ports[1].Silo);
        await Within(admitted.StopAsync);
        Assert.Empty(fatal.Errors);
    }

    private static FogConfiguredAdmissionList Admit(params (int Silo, int Gateway)[] ports) =>
        new(ports.Select((port, index) => new FogAdmittedSilo(
            new IPEndPoint(IPAddress.Loopback, port.Silo),
            "node" + index,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(port.Silo))))));

    private static IHost Silo(FogMembershipMountSlots slots, IAdmissionList admissions, (int Silo, int Gateway) ports, RecordingFatalErrorHandler fatal) =>
        new HostBuilder()
            .ConfigureHostOptions(host => host.ShutdownTimeout = TimeSpan.FromSeconds(5))
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .UseOrleans(silo => silo
                .ConfigureServices(services => services.AddSingleton<IFatalErrorHandler>(fatal))
                .UseFogClustering(Options, admissions, _ => new FogMembershipFileExecutor(slots, Options))
                .ConfigureEndpoints(IPAddress.Loopback, ports.Silo, ports.Gateway)
                .Configure<ClusterMembershipOptions>(membership =>
                {
                    membership.IAmAliveTablePublishTimeout = TimeSpan.FromSeconds(2);
                    membership.TableRefreshTimeout = TimeSpan.FromSeconds(1);
                    membership.ProbeTimeout = TimeSpan.FromSeconds(1);
                    membership.MaxJoinAttemptTime = TimeSpan.FromSeconds(10);
                }))
            .Build();

    private static IHost Client(FogMembershipMountSlots slots, IAdmissionList admissions) =>
        new HostBuilder()
            .ConfigureHostOptions(host => host.ShutdownTimeout = TimeSpan.FromSeconds(5))
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .UseOrleansClient(client => client
                .UseFogClustering(Options, admissions, _ => new FogMembershipFileExecutor(slots, Options)))
            .Build();

    // Each silo and client mounts the data node in a Fog kernel of its own, and the first to
    // need the table's files makes them: nobody sets the data node up beforehand.
    private static (int Silo, int Gateway) Free()
    {
        int One()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        return (One(), One());
    }

    private static async Task Within(Func<CancellationToken, Task> step)
    {
        using var cancel = new CancellationTokenSource(Bound);
        await step(cancel.Token).WaitAsync(Bound + TimeSpan.FromSeconds(5));
    }

    private static async Task<T> Within<T>(Func<CancellationToken, Task<T>> step)
    {
        using var cancel = new CancellationTokenSource(Bound);
        return await step(cancel.Token).WaitAsync(Bound + TimeSpan.FromSeconds(5));
    }

    private static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow + Bound;
        while (true)
        {
            T value = await read().WaitAsync(Bound);
            if (done(value) || DateTime.UtcNow > deadline)
            {
                Assert.True(done(value));
                return value;
            }

            await Task.Delay(200);
        }
    }

    // A host that is stopped, then let go, within a few seconds whether or not its silo answers,
    // so a cluster a broken table never formed cannot hold the test run open.
    private sealed class Teardown(IHost host) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await host.StopAsync(cancel.Token).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception)
            {
                // A silo that would not stop is let go below all the same.
            }

            try
            {
                await Task.Run(host.Dispose).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
                // The test has its answer; a stuck disposal is left behind.
            }
        }
    }
}
