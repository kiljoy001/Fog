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

        Assert.True(pid > init.Pid);
        Assert.Equal(request.Groups, kernel.ProcessHost.GroupIds(init));
    }

    [Fact]
    public async Task ForkReturnsTheChildPid()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask);

        Assert.True(pid > init.Pid);
    }

    [Fact]
    public async Task WaitReturnsOneChildMessage()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        Waitmsg message = await kernel.ProcessHost.WaitAsync(init);

        Assert.Equal(init.Pid + 1, message.Pid);
        Assert.Equal("child", message.Message);
    }

    [Fact]
    public async Task KillReturnsTheKillStatus()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        Waitmsg message = await kernel.ProcessHost.KillAsync(init, "kill");

        Assert.Equal(init.Pid, message.Pid);
        Assert.Equal("kill", message.Message);
    }

    [Fact]
    public async Task GroupIdsReportsTheGroupsTheProcessJoined()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        ProcessGroupIds groups = kernel.ProcessHost.GroupIds(init);

        Assert.Equal("ns", groups.NamespaceGroupId);
        Assert.Equal("fd", groups.DescriptorGroupId);
        Assert.Equal("env", groups.EnvironmentGroupId);
        Assert.Equal(init.Pid, groups.NoteGroupId);
    }

    [Fact]
    public async Task LoadVisitsTheLoadersInOrder()
    {
        var seen = new List<string>();
        ExecLoader first = (_, _, _) =>
        {
            seen.Add("first");
            return ValueTask.FromResult<ProgramMain?>(null);
        };
        ExecLoader second = (_, _, _) =>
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
