using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Membership;
using NinePSharp.Fog.Membership.Tests.Support;
using NinePSharp.Fog.Namespaces;
using NinePSharp.Fog.ProcessGrains;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;

namespace NinePSharp.Fog.Silo.Tests.Support;

/// <summary>
/// Machines of one cluster, each with a Fog kernel that has mounted the data node and a silo host
/// built as an operator would build it, and a client that finds them through the table.
/// </summary>
internal sealed class FogMachines : IAsyncDisposable
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(40);

    private static readonly FogMembershipOptions Options = new("fog-silo-test", "silo-test", TimeSpan.FromSeconds(1));

    private readonly RecordingFatalErrorHandler fatal = new();
    private readonly GefsDataNode node = new();
    private readonly List<IHost> hosts = [];
    private readonly (int Silo, int Gateway)[] ports;
    private readonly FogConfiguredAdmissionList admissions;
    private IGrainFactory? grains;
    private int groups;

    internal FogMachines(int machines)
    {
        ports = [.. Enumerable.Range(0, machines).Select(_ => (Free(), Free()))];
        admissions = new(ports.Select((port, index) => new FogAdmittedSilo(
            new IPEndPoint(IPAddress.Loopback, port.Silo),
            "machine" + index,
            Convert.ToHexStringLower(SHA256.HashData(BitConverter.GetBytes(port.Silo))))));
    }

    internal IReadOnlyCollection<string> Fatal => fatal.Errors;

    private IGrainFactory Grains => grains ?? throw new InvalidOperationException("no client");

    public async ValueTask DisposeAsync()
    {
        foreach (IHost host in Enumerable.Reverse(hosts))
        {
            await StopAsync(host, TimeSpan.FromSeconds(10));
        }

        await node.DisposeAsync();
    }

    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    internal static async Task UntilAsync(Func<Task<bool>> done)
    {
        using var deadline = new CancellationTokenSource(Bound);
        while (!await done())
        {
            await Task.Delay(50, deadline.Token);
        }
    }

    internal async Task<FogSiloSettings> SettingsAsync(int machine) => new(
        Options,
        admissions,
        new IPEndPoint(IPAddress.Loopback, ports[machine].Silo),
        ports[machine].Gateway,
        await node.MountAsync(),
        "/n/cluster");

    internal async Task<IHost> StartAsync(int machine, Func<FogSiloSettings, FogSiloSettings>? change = null)
    {
        FogSiloSettings settings = await SettingsAsync(machine);
        IHost host = FogSiloHost.Build(change?.Invoke(settings) ?? settings, silo =>
        {
            silo.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
            silo.Services.AddSingleton<IFatalErrorHandler>(fatal);
            silo.Configure<ClusterMembershipOptions>(membership =>
            {
                membership.IAmAliveTablePublishTimeout = TimeSpan.FromSeconds(2);
                membership.TableRefreshTimeout = TimeSpan.FromSeconds(1);
                membership.ProbeTimeout = TimeSpan.FromSeconds(1);
                membership.NumMissedProbesLimit = 2;
                membership.NumVotesForDeathDeclaration = 1;
                membership.MaxJoinAttemptTime = TimeSpan.FromSeconds(10);
            });
        });
        hosts.Add(host);
        await host.StartAsync().WaitAsync(Bound);
        return host;
    }

    /// <summary>Ends a silo as a lost machine would, telling nobody.</summary>
    internal async Task LoseAsync(IHost host)
    {
        hosts.Remove(host);
        await StopAsync(host, TimeSpan.Zero);
    }

    internal async Task ConnectAsync()
    {
        FogMembershipMountSlots slots = await node.SlotsAsync();
        IHost client = new HostBuilder()
            .UseOrleansClient(builder => builder.UseFogClustering(Options, admissions, _ => new FogMembershipFileExecutor(slots, Options)))
            .Build();
        hosts.Add(client);
        await client.StartAsync().WaitAsync(Bound);
        grains = client.Services.GetRequiredService<IGrainFactory>();
        await Grains.GetGrain<IFogRootGrain>("root").InitializeAsync();
    }

    internal IFogProcessGrain Process(long pid) => Grains.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    internal async Task<SiloAddress> AddressAsync(int machine) =>
        (await Grains.GetGrain<IManagementGrain>(0).GetHosts(onlyActive: true)).Keys.Single(silo => silo.Endpoint.Port == ports[machine].Silo);

    /// <summary>Spawns a process with groups of its own on the machine named.</summary>
    internal async Task<long> SpawnAsync(long parent, int machine)
    {
        long pid = await Grains.GetGrain<IPidAllocatorGrain>("pids").ReserveAsync();
        string own = $"{pid}-{++groups}";
        IVProcessGroupGrain space = Grains.GetGrain<IVProcessGroupGrain>("ns-" + own);
        await space.InitializeEmptyAsync();
        IFogRootGrain root = Grains.GetGrain<IFogRootGrain>("root");
        foreach ((string name, string provider, string device) in new[] { ("fd", "dup", "#d"), ("dev", "cons", "#c"), ("env", "env", "#e") })
        {
            var source = new ResourceHandleModel(new ResourceIdentityModel(provider, device, 0), QidType.QTDIR, 0);
            await space.MountAsync(source, await root.CreateEntryAsync("/" + name, directory: true), MountFlags.Replace, string.Empty);
        }

        await space.MountAsync(FogRam.Root("tmp-" + own), await root.CreateEntryAsync("/tmp", directory: true), MountFlags.Replace | MountFlags.Create, string.Empty);
        RequestContext.Set(IPlacementDirector.PlacementHintKey, await AddressAsync(machine));
        try
        {
            await Process(pid).SpawnAsync(new FogProcessSpawnModel
            {
                ParentPid = parent,
                Flags = (int)RforkFlags.Fdg,
                User = "glenda",
                Text = "child",
                NamespaceGroupId = "ns-" + own,
                DescriptorGroupId = "fd-" + own,
                EnvironmentGroupId = "env-" + own,
                NoteGroupId = pid,
                RootProvider = FogSharedRoot.Provider,
                RootDevice = "root",
                RootPath = 1,
            });
        }
        finally
        {
            RequestContext.Clear();
        }

        return pid;
    }

    internal async Task RunAsync(long pid, string fixture, params string[] argv)
    {
        FogStartResultModel started = await Process(pid).StartAsync("/bin/" + argv[0], Fixture(fixture), argv);
        Assert.True(string.IsNullOrEmpty(started.Error), started.Error);
    }

    internal Task<FogWaitmsgModel> WaitAsync(long pid) => Process(pid).WaitAsync(CancellationToken.None).WaitAsync(Bound);

    private static async Task StopAsync(IHost host, TimeSpan patience)
    {
        using var cancel = new CancellationTokenSource(patience);
        try
        {
            await host.StopAsync(cancel.Token).WaitAsync(Bound);
        }
        catch (Exception)
        {
            // A silo that would not stop is let go below all the same.
        }

        try
        {
            await Task.Run(host.Dispose).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception)
        {
            // The test has its answer; a stuck disposal is left behind.
        }
    }

    private static int Free()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
