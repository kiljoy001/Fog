using NinePSharp.Constants;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>The in-process host and factory: the branches a grain host does not take.</summary>
public sealed class LocalProcessTests
{
    [Fact]
    public void TheHostRefusesANullKernelAndNullLoaders()
    {
        Assert.Throws<ArgumentNullException>(() => new LocalProcessHost(null!, []));
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Assert.Throws<ArgumentNullException>(() => new LocalProcessHost(kernel, null!));
    }

    [Fact]
    public async Task SpawnRefusesANullRequestAndACancelledCaller()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.SpawnAsync(null!));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await host.SpawnAsync(Request(init.Pid), cancel.Token));
    }

    [Fact]
    public async Task SpawnWithoutAParentMakesARootWithNoAdoptedChild()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);

        long pid = await host.SpawnAsync(Request(0));

        Process child = kernel.Processes[pid];
        Assert.Equal(0, child.ParentPid);
        Assert.False(child.IsReaped());
        await Assert.ThrowsAsync<SyscallException>(() => init.WaitAsync());
    }

    [Fact]
    public async Task SpawnWithAParentAdoptsTheChild()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);

        long pid = await host.SpawnAsync(Request(init.Pid));

        Assert.Equal(init.Pid, kernel.Processes[pid].ParentPid);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => init.WaitAsync(cancel.Token));
    }

    [Fact]
    public async Task ForkRefusesANullParentANullBodyAndACancelledCaller()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.ForkAsync(null!, RforkFlags.Proc, _ => Task.CompletedTask));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.ForkAsync(init, RforkFlags.Proc, null!));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await host.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask, cancel.Token));
    }

    [Fact]
    public async Task WaitRefusesANullParent()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        var host = new LocalProcessHost(kernel, []);

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.WaitAsync(null!));
    }

    [Fact]
    public async Task KillRefusesANullTargetAndACancelledCaller()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.KillAsync(null!, "kill"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await host.KillAsync(init, "kill", cancel.Token));
    }

    [Fact]
    public async Task KillOfAProcessThatHasEndedWithNoStatusHasNoMessage()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        long pid = await host.ForkAsync(init, RforkFlags.Proc, async child => child.Exits(null));
        Process target = kernel.Processes[pid];
        await target.WaitForExitAsync();

        Waitmsg message = await host.KillAsync(target, "kill");

        Assert.Equal(pid, message.Pid);
        Assert.Equal(string.Empty, message.Message);
    }

    [Fact]
    public async Task GroupIdsReportsTheRequestGroupsAndTheProcessOwnForAnother()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        ProcessSpawnRequest request = Request(init.Pid);
        long pid = await host.SpawnAsync(request);
        Process spawned = kernel.Processes[pid];
        Process foreign = kernel.ProcessFactory.Create(kernel, 900, 0, request.Groups, "glenda", "foreign");

        Assert.Equal(request.Groups, host.GroupIds(spawned));
        Assert.Equal($"ns-{foreign.Pid}", host.GroupIds(foreign).NamespaceGroupId);
        Assert.Equal($"fd-{foreign.Pid}", host.GroupIds(foreign).DescriptorGroupId);
        Assert.Equal($"env-{foreign.Pid}", host.GroupIds(foreign).EnvironmentGroupId);
        await Assert.ThrowsAsync<ArgumentNullException>(async () => host.GroupIds(null!));
    }

    [Fact]
    public async Task LoadRefusesANullProcessACancelledCallerAndReportsNoLoader()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        ExecLoader none = (_, _, _, _) => ValueTask.FromResult<ProgramMain?>(null);
        var host = new LocalProcessHost(kernel, [none]);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await host.LoadAsync(null!, "/bin/x", new byte[4]));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await host.LoadAsync(init, "/bin/x", new byte[4], cancel.Token));
        Assert.Null(await host.LoadAsync(init, "/bin/x", new byte[4]));
    }

    [Fact]
    public async Task TheFactoryRefusesANullKernelAndNullGroups()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        ProcessGroupIds groups = new("ns", "fd", "env", 1);
        var factory = new LocalProcessFactory();

        Assert.Throws<ArgumentNullException>(() => factory.Create(null!, 10, 0, groups, "glenda", "child"));
        Assert.Throws<ArgumentNullException>(() => factory.Create(kernel, 10, 0, null!, "glenda", "child"));
    }

    [Fact]
    public async Task TheFactorySharesGroupsByIDAndFindsAParentThatNoProcessTableHolds()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var factory = new LocalProcessFactory();
        var groups = new ProcessGroupIds("ns-shared", "fd-shared", "env-shared", 1);

        Process first = factory.Create(kernel, 100, init.Pid, groups, "glenda", "first");
        Process second = factory.Create(kernel, 101, init.Pid, groups, "glenda", "second");
        Process orphan = factory.Create(kernel, 102, 500, groups, "glenda", "orphan");

        Assert.Equal(first.ParentPid, second.ParentPid);
        Assert.Equal(init.Pid, first.ParentPid);
        Assert.Equal(500, orphan.ParentPid);
        Assert.Equal("orphan", orphan.Text);
    }

    [Fact]
    public async Task ARootProcessGetsARootAndACurrentDirectoryOfItsOwn()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var host = new LocalProcessHost(kernel, []);
        long pid = await host.SpawnAsync(Request(0));
        Process child = kernel.Processes[pid];

        Stat root = await child.StatAsync("/");
        Stat dev = await child.StatAsync("dev");
        int directory = await child.OpenAsync("dev", NinePConstants.OREAD);
        await child.CloseAsync(directory);
        Assert.True((root.Qid.Type & QidType.QTDIR) != 0);
        Assert.Equal("dev", dev.Name);
        Assert.NotEqual(init.Pid, child.Pid);
    }

    private static ProcessSpawnRequest Request(long parent) => new(
        parent,
        RforkFlags.Proc,
        "glenda",
        "child",
        new ProcessGroupIds("ns", "fd", "env", parent));
}
