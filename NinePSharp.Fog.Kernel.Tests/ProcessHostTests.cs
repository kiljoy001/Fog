using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>PG-001, PG-003, PG-006, PG-007 and PG-010: the activation-local process host seam.</summary>
public sealed class ProcessHostTests
{
    [Fact]
    public async Task SpawnReservesAPidAndKeepsTheRequestedGroups()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        ProcessSpawnRequest request = Request(init.Pid);

        long pid = await kernel.ProcessHost.SpawnAsync(request);

        Process child = kernel.Processes[pid];
        Assert.True(pid > init.Pid);
        Assert.Equal(request.Groups, kernel.ProcessHost.GroupIds(child));
    }

    [Fact]
    public async Task ForkReturnsTheChildPid()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask);

        Assert.True(pid > init.Pid);
        Waitmsg message = await kernel.ProcessHost.WaitAsync(init);
        Assert.Equal(pid, message.Pid);
    }

    [Fact]
    public async Task WaitReturnsOneChildMessage()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask);

        Waitmsg message = await kernel.ProcessHost.WaitAsync(init);

        Assert.Equal(pid, message.Pid);
        Assert.Equal($"{init.Text} {pid}: main", message.Message);
    }

    [Fact]
    public async Task KillReturnsTheKillStatus()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Fdg, async child => await child.SleepAsync(60000));
        Process target = kernel.Processes[pid];

        Waitmsg message = await kernel.ProcessHost.KillAsync(target, "kill");

        Assert.Equal(pid, message.Pid);
        Assert.Contains("kill", message.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GroupIdsReportsTheGroupsTheProcessJoined()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        ProcessGroupIds parentGroups = kernel.ProcessHost.GroupIds(init);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, async _ => await gate.Task);
        Process child = kernel.Processes[pid];

        Assert.Equal(parentGroups, kernel.ProcessHost.GroupIds(child));

        gate.SetResult();
        Waitmsg message = await kernel.ProcessHost.WaitAsync(init);
        Assert.Equal(pid, message.Pid);
    }

    [Fact]
    public async Task LoadVisitsTheLoadersInOrder()
    {
        var seen = new List<string>();
        ExecLoader first = (_, _, _, _) =>
        {
            seen.Add("first");
            return ValueTask.FromResult<ProgramMain?>(null);
        };
        ExecLoader second = (_, _, _, _) =>
        {
            seen.Add("second");
            return ValueTask.FromResult<ProgramMain?>((_, _) => Task.CompletedTask);
        };
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), loaders: [first, second]);
        Process init = await kernel.BootAsync();

        ProgramMain? program = await kernel.ProcessHost.LoadAsync(init, "/bin/program", new byte[4]);

        Assert.NotNull(program);
        Assert.Equal(new[] { "first", "second" }, seen);
    }

    [Fact]
    public async Task TheFactoryBuildsAnActivationLocalProcess()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        ProcessGroupIds groups = Request(init.Pid).Groups;

        Process child = kernel.ProcessFactory.Create(kernel, 100, init.Pid, groups, "glenda", "child");

        Assert.Equal(100, child.Pid);
        Assert.Equal(init.Pid, child.ParentPid);
        Assert.Equal("child", child.Text);
    }

    private static ProcessSpawnRequest Request(long parent) => new(
        parent,
        RforkFlags.Proc,
        "glenda",
        "child",
        new ProcessGroupIds("ns", "fd", "env", parent));
}
