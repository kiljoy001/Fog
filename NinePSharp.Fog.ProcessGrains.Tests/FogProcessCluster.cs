using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NinePSharp.Constants;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Namespaces;
using NinePSharp.Fog.Namespaces.Tests.Support;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Orleans.TestingHost;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>
/// The three-silo in-process TestCluster for the Stage 5 placement, spawn, exec, wait, kill and
/// shared-namespace scenarios.
/// </summary>
public sealed class FogProcessCluster
{
    private readonly TestCluster cluster;
    private readonly IGrainFactory grains;
    private readonly IPidAllocatorGrain pids;
    private readonly ITestApplicationGrain application;
    private readonly IFogRootGrain root;
    private readonly Dictionary<(long Pid, string Path), byte[]> images = new();
    private long nextGroupId;

    private FogProcessCluster(TestCluster cluster)
    {
        this.cluster = cluster;
        grains = cluster.GrainFactory;
        pids = grains.GetGrain<IPidAllocatorGrain>("pids");
        application = grains.GetGrain<ITestApplicationGrain>("app");
        root = grains.GetGrain<IFogRootGrain>("root");
    }

    /// <summary>Gets the cluster's grain factory, for the group-grain coverage tests.</summary>
    public IGrainFactory GrainFactory => grains;

    /// <summary>Starts the three in-process silos.</summary>
    public static async Task<FogProcessCluster> StartAsync()
    {
        var builder = new TestClusterBuilder(3);
        builder.AddSiloBuilderConfigurator<SiloConfigurator>();
        var cluster = builder.Build();
        cluster.Deploy();
        await cluster.WaitForLivenessToStabilizeAsync();
        var result = new FogProcessCluster(cluster);
        await result.application.SeedAsync("hello", "from-a");
        await result.root.InitializeAsync();
        return result;
    }

    /// <summary>Spawns a child and forces its grain onto the named silo.</summary>
    public Task<long> SpawnAsync(long parentPid, RforkFlags flags, TestSilo silo)
        => SpawnCoreAsync(parentPid, flags, silo);

    /// <summary>Spawns a child with no placement hint, so the director chooses a compatible silo.</summary>
    public Task<long> SpawnUnplacedAsync(long parentPid, RforkFlags flags)
        => SpawnCoreAsync(parentPid, flags, null);

    /// <summary>Installs a Dis image at a path for a process.</summary>
    public Task InstallAsync(long pid, string path, byte[] image)
    {
        images[(pid, path)] = image;
        return Task.CompletedTask;
    }

    /// <summary>Runs a Dis image through the process grain's real exec path.</summary>
    public async Task ExecAsync(long pid, string path, string[] argv)
    {
        if (!images.TryGetValue((pid, path), out byte[]? image))
        {
            throw new FileNotFoundException(path);
        }

        FogStartResultModel result = await Grain(pid).StartAsync(path, image, argv);
        if (!result.Started)
        {
            throw new SyscallException(result.Error);
        }
    }

    /// <summary>Reads the standard output the process has written.</summary>
    public Task<string> StdoutAsync(long pid) => Grain(pid).ReadStdoutAsync();

    /// <summary>Opens a parent-namespace file, reads the bytes, and leaves the descriptor at fd.</summary>
    public Task<bool> OpenAtAsync(long pid, string path, int bytes, int fd)
        => Grain(pid).OpenAtAsync(path, bytes, fd);

    /// <summary>Reports whether a path exists in the process's namespace.</summary>
    public Task<bool> FileExistsAsync(long pid, string path)
        => Grain(pid).ExistsAsync(path);

    /// <summary>Waits for one child of the parent.</summary>
    public async Task<Waitmsg> WaitAsync(long parentPid)
    {
        FogWaitmsgModel message = await Grain(parentPid).WaitAsync(CancellationToken.None);
        return new Waitmsg(message.Pid, message.Message);
    }

    /// <summary>Kills a child and returns its terminal message.</summary>
    public async Task<Waitmsg> KillAsync(long pid)
    {
        FogWaitmsgModel message = await Grain(pid).KillAsync("kill");
        return new Waitmsg(message.Pid, message.Message);
    }

    /// <summary>Binds a shared resource into the process's namespace group.</summary>
    public async Task BindAsync(long pid, string name, string old)
    {
        FogProcessState state = await Grain(pid).GetStateAsync();
        ResourceHandleModel mountPoint = await root.CreateEntryAsync(name, directory: true);
        var applicationRoot = new ResourceHandleModel(
            new ResourceIdentityModel(TestApplicationGrain.Provider, "app", 1),
            QidType.QTDIR,
            0);
        await Group(state.NamespaceGroupId).MountAsync(applicationRoot, mountPoint, MountFlags.Replace, old);
    }

    /// <summary>Reads a file through the process's namespace group.</summary>
    public async Task<string> ReadAsync(long pid, string path)
    {
        FogProcessState state = await Grain(pid).GetStateAsync();
        NamespaceSnapshotModel snapshot = await Group(state.NamespaceGroupId).GetSnapshotAsync();
        bool mounted = snapshot.MountHeads
            .SelectMany(head => head.Mounts)
            .Any(mount => mount.Target.Identity.Provider == TestApplicationGrain.Provider && mount.Target.Identity.Device == "app");
        if (!mounted)
        {
            throw new FileNotFoundException(path);
        }

        string name = path[(path.LastIndexOf('/') + 1)..];
        ResourceHandleModel appRoot = ApplicationRoot();
        ResourceHandleModel file = await application.WalkAsync(appRoot, name)
            ?? throw new FileNotFoundException(path);
        var context = new ResourceOperationContextModel(new ResourceOperationIdModel("cluster", 1), pid, "glenda");
        ResourceOpenHandleModel open = await application.OpenAsync(file, NinePConstants.OREAD, context);
        try
        {
            byte[] data = await application.ReadAsync(open, 0, 4096);
            return Encoding.UTF8.GetString(data);
        }
        finally
        {
            await application.ClunkAsync(open, context);
        }
    }

    /// <summary>Gets the silo the process grain is active on.</summary>
    public async Task<TestSilo> SiloOf(long pid)
    {
        string host = await Grain(pid).GetHostAsync();
        for (int i = 0; i < cluster.Silos.Count; i++)
        {
            if (string.Equals(cluster.Silos[i].SiloAddress.ToString(), host, StringComparison.Ordinal))
            {
                return (TestSilo)i;
            }
        }

        throw new InvalidOperationException($"the process is on unknown silo {host}");
    }

    /// <summary>Stops every silo.</summary>
    public async Task StopAsync()
    {
        await cluster.StopAllSilosAsync();
        cluster.Dispose();
    }

    /// <summary>Deactivates one process grain and waits for the deactivation.</summary>
    public Task DeactivateAsync(long pid)
        => cluster.DeactivateAsync(Grain(pid));

    /// <summary>Reserves one PID from the cluster allocator.</summary>
    public Task<long> ReservePidAsync() => pids.ReserveAsync();

    /// <summary>Deactivates the cluster PID allocator to prove its state was written.</summary>
    public Task DeactivatePidAllocatorAsync() => cluster.DeactivateAsync(pids);

    private static ResourceHandleModel ApplicationRoot()
        => new(new ResourceIdentityModel(TestApplicationGrain.Provider, "app", 1), QidType.QTDIR, 0);

    private IFogProcessGrain Grain(long pid)
        => grains.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    private IVProcessGroupGrain Group(string id) => grains.GetGrain<IVProcessGroupGrain>(id);

    private async Task<long> SpawnCoreAsync(long parentPid, RforkFlags flags, TestSilo? silo)
    {
        long pid = await pids.ReserveAsync();
        ProcessGroupIds parentGroups = parentPid == 0
            ? await RootGroupsAsync()
            : await GroupsAsync(parentPid);
        ProcessGroupIds groups = ProcessGroupPlanner.Plan(parentGroups, flags, NextId);
        await CreateNamespaceAsync(parentGroups, groups, flags);
        string key = pid.ToString(CultureInfo.InvariantCulture);
        if (silo is { } chosen)
        {
            RequestContext.Set(IPlacementDirector.PlacementHintKey, Address(chosen));
        }

        try
        {
            await grains.GetGrain<IFogProcessGrain>(key).SpawnAsync(new FogProcessSpawnModel
            {
                ParentPid = parentPid,
                Flags = (int)flags,
                User = "glenda",
                Text = "child",
                NamespaceGroupId = groups.NamespaceGroupId,
                DescriptorGroupId = groups.DescriptorGroupId,
                EnvironmentGroupId = groups.EnvironmentGroupId,
                NoteGroupId = groups.NoteGroupId,
                RootProvider = "fog-root",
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

    private async Task<ProcessGroupIds> RootGroupsAsync()
    {
        string namespaces = Next("ns");
        await Group(namespaces).InitializeEmptyAsync();
        await MountWorkspaceAsync(namespaces);
        return new ProcessGroupIds(namespaces, Next("fd"), Next("env"), NextId());
    }

    private async Task<ProcessGroupIds> GroupsAsync(long pid)
    {
        FogProcessState state = await Grain(pid).GetStateAsync();
        return new ProcessGroupIds(state.NamespaceGroupId, state.DescriptorGroupId, state.EnvironmentGroupId, state.NoteGroupId);
    }

    private async Task CreateNamespaceAsync(ProcessGroupIds parent, ProcessGroupIds child, RforkFlags flags)
    {
        if ((flags & RforkFlags.Nameg) != 0)
        {
            await Group(parent.NamespaceGroupId).CloneToAsync(child.NamespaceGroupId);
        }
        else if ((flags & RforkFlags.Cnameg) != 0 || child.NamespaceGroupId != parent.NamespaceGroupId)
        {
            await Group(child.NamespaceGroupId).InitializeEmptyAsync();
            await MountWorkspaceAsync(child.NamespaceGroupId);
        }
    }

    private async Task MountWorkspaceAsync(string namespaceGroupId)
    {
        ResourceHandleModel target = await root.CreateEntryAsync("/tmp", directory: true);
        var workspaceRoot = new ResourceHandleModel(
            new ResourceIdentityModel(TestWorkspaceGrain.Provider, "#w1", 1),
            QidType.QTDIR,
            0);
        await Group(namespaceGroupId).MountAsync(workspaceRoot, target, MountFlags.Replace | MountFlags.Create, string.Empty);
    }

    private string Next(string prefix) => $"{prefix}-{Interlocked.Increment(ref nextGroupId)}";

    private long NextId() => Interlocked.Increment(ref nextGroupId);

    private SiloAddress Address(TestSilo silo) => cluster.Silos[(int)silo].SiloAddress;

    private sealed class SiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.AddMemoryGrainStorageAsDefault();
            siloBuilder.AddPlacementDirector<FogProcessPlacementStrategy, FogProcessPlacementDirector>();
            siloBuilder.ConfigureServices(services =>
            {
                services.AddSingleton<IResourceOperations>(provider => new OrleansResourceOperations(
                    new RegisteredMountableResourceResolver(provider.GetRequiredService<IGrainFactory>(), new[]
                    {
                        ResourceProviderRegistration.For<ITestApplicationGrain>(TestApplicationGrain.Provider),
                        ResourceProviderRegistration.For<ITestWorkspaceGrain>(TestWorkspaceGrain.Provider),
                        ResourceProviderRegistration.For<IFogRootGrain>("fog-root"),
                    })));
                services.AddSingleton<ExecLoader>(new DisLoader().LoadAsync);
            });
        }
    }
}
