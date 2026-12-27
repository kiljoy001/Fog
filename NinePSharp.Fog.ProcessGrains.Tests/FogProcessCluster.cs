using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NinePSharp.Constants;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Namespaces;
using NinePSharp.Fog.Namespaces.Tests.Support;
using NinePSharp.Fog.Wasm;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Runtime.Hosting;
using Orleans.Runtime.Placement;
using Orleans.TestingHost;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>
/// The three-silo in-process TestCluster for the Stage 5 placement, spawn, exec, wait, kill and
/// shared-namespace scenarios.
/// </summary>
public sealed class FogProcessCluster
{
    private static readonly (string Name, string Provider, string Device, MountFlags Flags)[] Standard =
    [
        ("fd", "dup", "#d", MountFlags.Replace),
        ("env", "env", "#e", MountFlags.Replace | MountFlags.Create),
        ("dev", "cons", "#c", MountFlags.Replace),
        ("proc", "proc", "#p", MountFlags.Replace),
        ("net", "ip", "#I", MountFlags.Replace),
        ("srv", "srv", "#s", MountFlags.Replace | MountFlags.Create),
    ];

    private readonly TestCluster cluster;
    private readonly string clusterId;
    private readonly IPidAllocatorGrain pids;
    private readonly ITestApplicationGrain application;
    private readonly IFogRootGrain root;
    private readonly Dictionary<string, ResourceHandleModel> standard = new(StringComparer.Ordinal);
    private readonly Dictionary<(long Pid, string Path), byte[]> images = new();
    private IGrainFactory grains;
    private long nextGroupId;

    private FogProcessCluster(TestCluster cluster, string clusterId)
    {
        this.clusterId = clusterId;
        this.cluster = cluster;
        grains = cluster.GrainFactory;
        pids = grains.GetGrain<IPidAllocatorGrain>("pids");
        application = grains.GetGrain<ITestApplicationGrain>("app");
        root = grains.GetGrain<IFogRootGrain>("root");
    }

    private enum WasmMode
    {
        None,
        Helper,
        Admission,
        WallLimit,
        FailureFault,
        RegistryFault,
        ShortClientCalls,
    }

    /// <summary>Gets the cluster's grain factory, for the group-grain coverage tests.</summary>
    public IGrainFactory GrainFactory => grains;

    /// <summary>Gets the cluster's supervisor that adopts orphans.</summary>
    public ISupervisorGrain Supervisor => grains.GetGrain<ISupervisorGrain>("init");

    /// <summary>Gets the loader that counts this cluster's program loads.</summary>
    public CountingLoader Loader => CountingLoader.For(clusterId);

    /// <summary>Gets every state this cluster has stored, as it was written.</summary>
    public IReadOnlyList<string> RecordedWrites => SharedMemoryGrainStorage.Recorded(clusterId);

    /// <summary>Gets every line this cluster's silos have logged.</summary>
    public IReadOnlyList<string> RecordedLog => RecordingLoggerProvider.Recorded(clusterId);

    /// <summary>Starts the three in-process silos.</summary>
    public static Task<FogProcessCluster> StartAsync() => StartCoreAsync(WasmMode.None);

    /// <summary>Starts the three in-process silos with WASM applications run in the host helper.</summary>
    public static Task<FogProcessCluster> StartWithWasmHelperAsync() => StartCoreAsync(WasmMode.Helper);

    /// <summary>Starts the silos with a client whose calls are given up after five seconds.</summary>
    public static Task<FogProcessCluster> StartWithShortClientCallsAsync() => StartCoreAsync(WasmMode.ShortClientCalls);

    /// <summary>Starts the silos with one concurrent WASM helper admission slot.</summary>
    public static Task<FogProcessCluster> StartWithWasmAdmissionAsync() => StartCoreAsync(WasmMode.Admission);

    /// <summary>Starts the silos with a one-second WASM helper wall limit.</summary>
    public static Task<FogProcessCluster> StartWithWasmWallLimitAsync() => StartCoreAsync(WasmMode.WallLimit);

    /// <summary>Starts the silos with a failure notifier that throws once.</summary>
    public static Task<FogProcessCluster> StartWithFailureFaultAsync()
    {
        FaultOnceNotifier.Reset();
        return StartCoreAsync(WasmMode.FailureFault);
    }

    /// <summary>Starts the silos with a silo-failure sink that fails for a test window.</summary>
    public static Task<FogProcessCluster> StartWithRegistryFaultAsync()
    {
        FaultOnceSiloFailureSink.Reset();
        return StartCoreAsync(WasmMode.RegistryFault);
    }

    /// <summary>Spawns a child and forces its grain onto the named silo.</summary>
    public Task<long> SpawnAsync(long parentPid, RforkFlags flags, TestSilo silo)
        => SpawnCoreAsync(parentPid, flags, silo);

    /// <summary>Spawns a secret child and forces its grain onto the named silo.</summary>
    public Task<long> SpawnSecretAsync(long parentPid, RforkFlags flags, TestSilo silo)
        => SpawnCoreAsync(parentPid, flags, silo, secret: true);

    /// <summary>Spawns a child with an affinity key and an optional conflicting placement hint.</summary>
    public async Task<long> SpawnAffineAsync(long parentPid, RforkFlags flags, string affinity, TestSilo? silo)
    {
        RequestContext.Set(FogProcessPlacementDirector.AffinityKeyContextKey, affinity);
        try
        {
            return await SpawnCoreAsync(parentPid, flags, silo, affinity: affinity);
        }
        finally
        {
            RequestContext.Remove(FogProcessPlacementDirector.AffinityKeyContextKey);
        }
    }

    /// <summary>Spawns a child that shares the parent's descriptor group, as rfork does.</summary>
    public async Task<long> SpawnInheritingAsync(long parentPid, RforkFlags flags)
    {
        FogProcessState parent = await Grain(parentPid).GetStateAsync();
        string? affinity = (flags & (RforkFlags.Fdg | RforkFlags.Cfdg)) == 0 ? parent.Affinity : null;
        if (affinity is not null)
        {
            RequestContext.Set(FogProcessPlacementDirector.AffinityKeyContextKey, affinity);
        }

        try
        {
            return await SpawnCoreAsync(parentPid, flags, null);
        }
        finally
        {
            RequestContext.Remove(FogProcessPlacementDirector.AffinityKeyContextKey);
        }
    }

    /// <summary>Records one machine-bound resource's owner silo and returns the new epoch.</summary>
    public Task<AffinityRecordModel> RegisterAffinityAsync(string key, TestSilo silo)
        => grains.GetGrain<IAffinityRegistryGrain>("affinity").RegisterAsync(key, Address(silo).ToString());

    /// <summary>Gets one machine-bound resource's owner silo.</summary>
    public Task<string?> AffinityOwnerAsync(string key)
        => grains.GetGrain<IAffinityRegistryGrain>("affinity").OwnerAsync(key);

    /// <summary>Marks every resource owned by one dead silo as dead.</summary>
    public Task<string[]> FailAffinitySiloAsync(TestSilo silo)
        => grains.GetGrain<IAffinityRegistryGrain>("affinity").FailSiloAsync(Address(silo).ToString());

    /// <summary>Polls until a resource resolves to no owner or the timeout expires.</summary>
    public async Task<string?> WaitForAffinityOwnerAsync(string key, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        string? owner = await AffinityOwnerAsync(key);
        while (owner is not null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            owner = await AffinityOwnerAsync(key);
        }

        return owner;
    }

    /// <summary>Gets one silo's address as the cluster records it.</summary>
    public string SiloAddress(TestSilo silo) => Address(silo).ToString();

    /// <summary>Gets one silo's address, for a placement hint.</summary>
    public SiloAddress AddressOf(TestSilo silo) => Address(silo);

    /// <summary>Waits for membership to settle after a silo loss.</summary>
    public Task WaitForLivenessAsync() => cluster.WaitForLivenessToStabilizeAsync();

    /// <summary>Deactivates one grain directly, for group-state durability tests.</summary>
    public Task DeactivateGrainAsync(IGrain grain) => cluster.DeactivateAsync(grain);

    /// <summary>Spawns a child with no placement hint, so the director chooses a compatible silo.</summary>
    public Task<long> SpawnUnplacedAsync(long parentPid, RforkFlags flags)
        => SpawnCoreAsync(parentPid, flags, null);

    /// <summary>Adds one file to the application tree mounted at /n/shared.</summary>
    public Task SeedAsync(string name, string contents) => application.SeedAsync(name, contents);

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

        FogProcessState state = await Grain(pid).GetStateAsync();
        bool carried = state.Affinity is { Length: > 0 };
        if (carried)
        {
            RequestContext.Set(FogProcessPlacementDirector.AffinityKeyContextKey, state.Affinity!);
        }

        try
        {
            FogStartResultModel result = await Grain(pid).StartAsync(path, image, argv);
            if (!result.Started)
            {
                throw new SyscallException(result.Error);
            }
        }
        finally
        {
            if (carried)
            {
                RequestContext.Remove(FogProcessPlacementDirector.AffinityKeyContextKey);
            }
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

    /// <summary>Waits for one child of the parent, half a minute at most: the grain's own wait has no such end.</summary>
    /// <remarks>The grain is told to stop waiting too, or its silo would wait for it when the cluster stops.</remarks>
    public async Task<Waitmsg> WaitAsync(long parentPid)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        FogWaitmsgModel message = await Grain(parentPid).WaitAsync(limit.Token).WaitAsync(TimeSpan.FromSeconds(31));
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

    /// <summary>Reads one file from the workspace grain mounted at /tmp.</summary>
    public async Task<string> ReadWorkspaceAsync(string name)
    {
        ITestWorkspaceGrain workspace = grains.GetGrain<ITestWorkspaceGrain>("#w1");
        var root = new ResourceHandleModel(
            new ResourceIdentityModel(TestWorkspaceGrain.Provider, "#w1", 1),
            QidType.QTDIR,
            0);
        ResourceHandleModel? file = await workspace.WalkAsync(root, name)
            ?? throw new FileNotFoundException(name);
        var context = new ResourceOperationContextModel(new ResourceOperationIdModel("cluster", 1), 1, "glenda");
        ResourceOpenHandleModel open = await workspace.OpenAsync(file, NinePConstants.OREAD, context);
        try
        {
            return Encoding.UTF8.GetString(await workspace.ReadAsync(open, 0, 4096));
        }
        finally
        {
            await workspace.ClunkAsync(open, context);
        }
    }

    /// <summary>Waits for a workspace file to hold the expected text, polling the observable condition.</summary>
    public async Task<string> WaitForWorkspaceAsync(string name, string expected, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                string content = await ReadWorkspaceAsync(name);
                if (string.Equals(content, expected, StringComparison.Ordinal))
                {
                    return content;
                }
            }
            catch (FileNotFoundException)
            {
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"workspace file {name} did not become {expected} within {timeout}");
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

    /// <summary>Stops every silo, letting go of an image a failed test left held.</summary>
    public async Task StopAsync()
    {
        Loader.ReleaseHeld();
        await cluster.StopAllSilosAsync();
        cluster.Dispose();
    }

    /// <summary>Kills one silo, as a machine loss does.</summary>
    /// <remarks>
    /// The test then calls from a silo that is left, as Fog's own processes do. The cluster's client
    /// may still be sending through the dead one, whose gateway takes a call it can no longer answer,
    /// and the client hears nothing until that call times out.
    /// </remarks>
    public async Task KillSiloAsync(TestSilo silo)
    {
        SiloHandle left = cluster.Silos.First(other => other != cluster.Silos[(int)silo] && other.IsActive);
        grains = cluster.GetSiloServiceProvider(left.SiloAddress).GetRequiredService<IGrainFactory>();
        await cluster.KillSiloAsync(cluster.Silos[(int)silo]);
    }

    /// <summary>Deactivates one process grain and waits for the deactivation.</summary>
    public Task DeactivateAsync(long pid)
        => cluster.DeactivateAsync(Grain(pid));

    /// <summary>Gets a process's state as it is stored, without touching its grain.</summary>
    public FogProcessState? Stored(long pid)
        => SharedMemoryGrainStorage.Stored<FogProcessState>(clusterId, "fog-process", Grain(pid).GetGrainId());

    /// <summary>Puts a process's state back in storage, as a machine leaves it that dies before it can write.</summary>
    public void Store(long pid, FogProcessState state)
        => SharedMemoryGrainStorage.Store(clusterId, "fog-process", Grain(pid).GetGrainId(), state);

    /// <summary>Gets how often a process's state has been stored.</summary>
    public int StoredCount(long pid)
        => SharedMemoryGrainStorage.WriteCount(clusterId, "fog-process", Grain(pid).GetGrainId());

    /// <summary>Gets how often another grain's state has been stored.</summary>
    public int StoredCount(string stateName, IGrain grain)
        => SharedMemoryGrainStorage.WriteCount(clusterId, stateName, grain.GetGrainId());

    /// <summary>Holds this cluster's next process-state write open until it is released.</summary>
    public SharedMemoryGrainStorage.HeldWrite HoldNextProcessWrite() => SharedMemoryGrainStorage.HoldNextProcessWrite(clusterId);

    /// <summary>Reserves one PID from the cluster allocator.</summary>
    public Task<long> ReservePidAsync() => pids.ReserveAsync();

    /// <summary>Deactivates the cluster PID allocator to prove its state was written.</summary>
    public Task DeactivatePidAllocatorAsync() => cluster.DeactivateAsync(pids);

    private static ResourceHandleModel ApplicationRoot()
        => new(new ResourceIdentityModel(TestApplicationGrain.Provider, "app", 1), QidType.QTDIR, 0);

    private static async Task<FogProcessCluster> StartCoreAsync(WasmMode mode)
    {
        string clusterId = Guid.NewGuid().ToString("N");
        var builder = new TestClusterBuilder(3);
        builder.ConfigureHostConfiguration(config =>
            config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["FogTestCluster"] = clusterId,
            }));
        switch (mode)
        {
            case WasmMode.Admission:
                builder.AddSiloBuilderConfigurator<WasmAdmissionSiloConfigurator>();
                break;
            case WasmMode.WallLimit:
                builder.AddSiloBuilderConfigurator<WasmWallLimitSiloConfigurator>();
                break;
            case WasmMode.FailureFault:
                builder.AddSiloBuilderConfigurator<FailureFaultSiloConfigurator>();
                break;
            case WasmMode.RegistryFault:
                builder.AddSiloBuilderConfigurator<RegistryFaultSiloConfigurator>();
                break;
            case WasmMode.Helper:
                builder.AddSiloBuilderConfigurator<WasmHelperSiloConfigurator>();
                break;
            case WasmMode.ShortClientCalls:
                builder.AddSiloBuilderConfigurator<SiloConfigurator>();
                builder.AddClientBuilderConfigurator<ShortCallClientConfigurator>();
                break;
            default:
                builder.AddSiloBuilderConfigurator<SiloConfigurator>();
                break;
        }

        var cluster = builder.Build();
        cluster.Deploy();
        await cluster.WaitForLivenessToStabilizeAsync();
        var result = new FogProcessCluster(cluster, clusterId);
        await result.application.SeedAsync("hello", "from-a");
        await result.root.InitializeAsync();
        await result.InitializeStandardAsync();
        await result.PinWorkspaceAsync();
        return result;
    }

    private static void ConfigureSilo(ISiloBuilder siloBuilder, WasmMode mode, string clusterId)
    {
        siloBuilder.ConfigureServices(services =>
            services.AddGrainStorage("Default", (_, _) => new SharedMemoryGrainStorage(clusterId)));
        siloBuilder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(new RecordingLoggerProvider(clusterId)));
        siloBuilder.AddPlacementDirector<FogProcessPlacementStrategy, FogProcessPlacementDirector>();
        siloBuilder.AddProcessGrainLifecycle();
        siloBuilder.ConfigureServices(services =>
        {
            services.AddSingleton<IResourceOperations>(provider => new OrleansResourceOperations(
                new RegisteredMountableResourceResolver(provider.GetRequiredService<IGrainFactory>(), new[]
                {
                    ResourceProviderRegistration.For<ITestApplicationGrain>(TestApplicationGrain.Provider),
                    ResourceProviderRegistration.For<ITestWorkspaceGrain>(TestWorkspaceGrain.Provider),
                    ResourceProviderRegistration.For<IFogRootGrain>("fog-root"),
                })));
            services.AddSingleton<ExecLoader>(CountingLoader.For(clusterId).LoadAsync);
            services.AddSingleton<ExecLoader>(new DisLoader().LoadAsync);
            string? helper = mode is WasmMode.Helper or WasmMode.Admission or WasmMode.WallLimit
                ? Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll")
                : null;
            WasmLimits? limits = mode switch
            {
                WasmMode.Admission => new WasmLimits(ConcurrentProcesses: 1),
                WasmMode.WallLimit => new WasmLimits(WallTime: TimeSpan.FromSeconds(1)),
                _ => null,
            };
            services.AddSingleton<ExecLoader>(provider => new WasmLoader(
                TimeProvider.System,
                limits,
                helper,
                provider.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToString()).LoadAsync);
            services.AddSingleton<IProcessHelperReaper, WasmHelperReaper>();
            if (mode == WasmMode.FailureFault)
            {
                services.AddSingleton<IProcessFailureNotifier, FaultOnceNotifier>();
            }
            else if (mode == WasmMode.RegistryFault)
            {
                services.AddSingleton<ISiloFailureSink, FaultOnceSiloFailureSink>();
            }
        });
    }

    private IFogProcessGrain Grain(long pid)
        => grains.GetGrain<IFogProcessGrain>(pid.ToString(CultureInfo.InvariantCulture));

    // The workspace grain holds the side-effect file in memory. Pin it to silo 1 so killing the
    // process's silo does not erase the test's resource, as a production store would not.
    private async Task PinWorkspaceAsync()
    {
        RequestContext.Set(IPlacementDirector.PlacementHintKey, Address(TestSilo.One));
        try
        {
            ITestWorkspaceGrain workspace = grains.GetGrain<ITestWorkspaceGrain>("#w1");
            await workspace.GetParentAsync(new ResourceHandleModel(
                new ResourceIdentityModel(TestWorkspaceGrain.Provider, "#w1", 1),
                QidType.QTDIR,
                0));
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    private IVProcessGroupGrain Group(string id) => grains.GetGrain<IVProcessGroupGrain>(id);

    private async Task<long> SpawnCoreAsync(long parentPid, RforkFlags flags, TestSilo? silo, bool secret = false, string? affinity = null)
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
                Secret = secret,
                Affinity = affinity,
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
        await MountStandardAsync(namespaces);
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
            await MountStandardAsync(child.NamespaceGroupId);
        }
    }

    private async Task InitializeStandardAsync()
    {
        foreach ((string name, _, _, _) in Standard)
        {
            standard[name] = await root.CreateEntryAsync("/" + name, directory: true);
        }
    }

    private async Task MountStandardAsync(string namespaceGroupId)
    {
        foreach ((string name, string provider, string device, MountFlags flags) in Standard)
        {
            var source = new ResourceHandleModel(
                new ResourceIdentityModel(provider, device, 0),
                QidType.QTDIR,
                0);
            await Group(namespaceGroupId).MountAsync(source, standard[name], flags, string.Empty);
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

    private sealed class ShortCallClientConfigurator : IClientBuilderConfigurator
    {
        public void Configure(IConfiguration configuration, IClientBuilder clientBuilder)
            => clientBuilder.Configure<ClientMessagingOptions>(options => options.ResponseTimeout = TimeSpan.FromSeconds(5));
    }

    private sealed class SiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.None, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }

    private sealed class WasmHelperSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.Helper, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }

    private sealed class WasmAdmissionSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.Admission, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }

    private sealed class WasmWallLimitSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.WallLimit, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }

    private sealed class FailureFaultSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.FailureFault, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }

    private sealed class RegistryFaultSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder) => ConfigureSilo(siloBuilder, WasmMode.RegistryFault, siloBuilder.Configuration["FogTestCluster"] ?? "fog-tests");
    }
}
