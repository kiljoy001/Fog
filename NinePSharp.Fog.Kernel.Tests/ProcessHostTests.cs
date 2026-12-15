using System.Reflection;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Namespaces;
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
        Waitmsg message = await kernel.ProcessHost.WaitAsync(init).AsTask().WaitAsync(KernelDriver.Bound);
        Assert.Equal(pid, message.Pid);
    }

    [Fact]
    public async Task WaitReturnsOneChildMessage()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask);

        Waitmsg message = await kernel.ProcessHost.WaitAsync(init).AsTask().WaitAsync(KernelDriver.Bound);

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

        Waitmsg message = await kernel.ProcessHost.KillAsync(target, "kill").AsTask().WaitAsync(KernelDriver.Bound);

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
        Waitmsg message = await kernel.ProcessHost.WaitAsync(init).AsTask().WaitAsync(KernelDriver.Bound);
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

    [Fact]
    public async Task WaitWithNoChildrenFailsWithNoChild()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => init.WaitAsync().WaitAsync(TimeSpan.FromMilliseconds(200)));

        Assert.Equal(Errors.NoChild, error.Message);
    }

    [Fact]
    public async Task WaitForExitHonorsCancellation()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Fdg, async _ => await gate.Task);
        Process target = kernel.Processes[pid];
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => target.WaitForExitAsync(canceled.Token).WaitAsync(TimeSpan.FromMilliseconds(200)));

        gate.SetResult();
        await target.WaitForExitAsync().WaitAsync(KernelDriver.Bound);
    }

    [Fact]
    public async Task SpawnRejectsNullRequestAndCanceledToken()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(() => kernel.ProcessHost.SpawnAsync(null!).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kernel.ProcessHost.SpawnAsync(Request(init.Pid), canceled.Token).AsTask());
    }

    [Fact]
    public async Task SpawnAdoptsAChildIntoAPositiveParent()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        long pid = await kernel.ProcessHost.SpawnAsync(Request(init.Pid));
        Process child = kernel.Processes[pid];

        await child.RunExecAsync((_, _) => Task.CompletedTask, "/bin/done", ["done"]);

        Waitmsg message = await kernel.ProcessHost.WaitAsync(init).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(pid, message.Pid);
    }

    [Fact]
    public async Task SpawnWithZeroParentDoesNotAdoptIntoTheZeroSlot()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        kernel.Processes[0] = init;
        using var canceled = new CancellationTokenSource();
        try
        {
            await kernel.ProcessHost.SpawnAsync(Request(0));
            Task<Waitmsg> waiting = init.WaitAsync(canceled.Token);

            Assert.True(waiting.IsCompleted);
            await Assert.ThrowsAsync<SyscallException>(() => waiting);
        }
        finally
        {
            canceled.Cancel();
            kernel.Processes.TryRemove(0, out _);
        }
    }

    [Fact]
    public async Task ForkRejectsNullParentNullBodyAndCanceledToken()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => kernel.ProcessHost.ForkAsync(null!, RforkFlags.Proc, _ => Task.CompletedTask).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, null!).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kernel.ProcessHost.ForkAsync(init, RforkFlags.Proc, _ => Task.CompletedTask, canceled.Token).AsTask());
    }

    [Fact]
    public async Task WaitRejectsANullParent()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        await kernel.BootAsync();

        Assert.Throws<ArgumentNullException>(() => kernel.ProcessHost.WaitAsync(null!));
    }

    [Fact]
    public async Task KillRejectsANullTargetAndCanceledTokenBeforePosting()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        long pid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Fdg, async child => await child.SleepAsync(60000));
        Process target = kernel.Processes[pid];

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => kernel.ProcessHost.KillAsync(null!, "kill").AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kernel.ProcessHost.KillAsync(target, "interrupt", canceled.Token).AsTask());
        await Assert.ThrowsAsync<TimeoutException>(
            () => target.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(100)));
        await kernel.ProcessHost.KillAsync(target, "kill").AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task KillWithAnEmptyStatusReturnsAnEmptyMessage()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        Process target = kernel.ProcessFactory.Create(kernel, 100, init.Pid, Request(init.Pid).Groups, "glenda", "child");
        await target.RunExecAsync(
            (p, _) =>
            {
                p.Exits(null);
                return Task.CompletedTask;
            },
            "/bin/empty",
            ["empty"]);

        Waitmsg message = await kernel.ProcessHost.KillAsync(target, "noop").AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(100, message.Pid);
        Assert.Equal(string.Empty, message.Message);
    }

    [Fact]
    public async Task GroupIdsAndLoadRejectNullAndLoadHonorsCancellation()
    {
        ExecLoader loader = (_, _, _, _) => ValueTask.FromResult<ProgramMain?>(null);
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), loaders: [loader]);
        Process init = await kernel.BootAsync();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.Throws<ArgumentNullException>(() => kernel.ProcessHost.GroupIds(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => kernel.ProcessHost.LoadAsync(null!, "/x", new byte[4]).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kernel.ProcessHost.LoadAsync(init, "/x", new byte[4], canceled.Token).AsTask());
    }

    [Fact]
    public async Task DefaultGroupsUseTheProcessPidAndNoteGroup()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var groups = new ProcessGroupIds("ns-x", "fd-x", "env-x", 55);
        Process child = kernel.ProcessFactory.Create(kernel, 100, init.Pid, groups, "glenda", "child");

        Assert.Equal(new ProcessGroupIds("ns-100", "fd-100", "env-100", 55), kernel.ProcessHost.GroupIds(child));
    }

    [Fact]
    public async Task KillContinuesOffTheCallersContext()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long firstPid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Fdg, async _ => await firstGate.Task);
        long secondPid = await kernel.ProcessHost.ForkAsync(init, RforkFlags.Fdg, async _ => await secondGate.Task);
        Process baseline = kernel.Processes[firstPid];
        Process target = kernel.Processes[secondPid];
        int baselinePosts = PostsWhile(() =>
        {
            Task<string> waiting = KillWithConfigureAwaitFalseAsync(baseline, "kill").AsTask();
            Task.Run(() => firstGate.SetResult()).GetAwaiter().GetResult();
            return waiting;
        });
        int killPosts = PostsWhile(() =>
        {
            Task<Waitmsg> waiting = kernel.ProcessHost.KillAsync(target, "kill").AsTask();
            Task.Run(() => secondGate.SetResult()).GetAwaiter().GetResult();
            return waiting;
        });

        Assert.Equal(baselinePosts, killPosts);
    }

    [Fact]
    public void LoadContinuesOffTheCallersContext()
    {
        var gate = new TaskCompletionSource<ProgramMain?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ExecLoader loader = (_, _, _, _) => new ValueTask<ProgramMain?>(gate.Task);
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), loaders: [loader]);
        Process init = kernel.BootAsync().GetAwaiter().GetResult();

        int posts = PostsWhile(() =>
        {
            Task<ProgramMain?> loading = kernel.ProcessHost.LoadAsync(init, "/x", new byte[4]).AsTask();
            Task.Run(() => gate.SetResult((_, _) => Task.CompletedTask)).GetAwaiter().GetResult();
            return loading;
        });

        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task FactoryRejectsNullKernelAndGroups()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var groups = Request(init.Pid).Groups;

        Assert.Throws<ArgumentNullException>(() => kernel.ProcessFactory.Create(null!, 100, 0, groups, "glenda", "child"));
        Assert.Throws<ArgumentNullException>(() => kernel.ProcessFactory.Create(kernel, 100, 0, null!, "glenda", "child"));
    }

    [Fact]
    public async Task FactoryChildInheritsTheParentsDot()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        ProcessGroupIds groups = kernel.ProcessHost.GroupIds(init);
        await init.ChdirAsync("/tmp");

        Process dotChild = kernel.ProcessFactory.Create(kernel, 101, init.Pid, groups, "glenda", "child");

        Assert.Equal("tmp", (await dotChild.StatAsync(".")).Name);
    }

    [Fact]
    public async Task FactoryRootChildHasNoParentIdOrParentProcess()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        kernel.Processes[0] = init;
        try
        {
            Assert.Throws<KeyNotFoundException>(() => kernel.Table.Get(0));
            Process child = kernel.ProcessFactory.Create(kernel, 100, 0, Request(0).Groups, "glenda", "child");

            Assert.Null(VProcessParentId(child));
            Assert.Null(ParentProcess(child));
        }
        finally
        {
            kernel.Processes.TryRemove(0, out _);
        }

        Process withParent = kernel.ProcessFactory.Create(kernel, 101, init.Pid, Request(init.Pid).Groups, "glenda", "child");
        Assert.Same(init, ParentProcess(withParent));
    }

    [Fact]
    public async Task FactoryChildSharesTheParentsNamespaceBindThroughItsGroup()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var parentGroups = new ProcessGroupIds("ns-bind", "fd-bind", "env-bind", init.Pid);
        var otherGroups = new ProcessGroupIds("ns-other", "fd-other", "env-other", init.Pid);
        Process parent = kernel.ProcessFactory.Create(kernel, 100, init.Pid, parentGroups, "glenda", "parent");
        await parent.BindAsync("/dev", "/n", MountFlags.Replace);

        Process sameGroup = kernel.ProcessFactory.Create(kernel, 101, parent.Pid, parentGroups, "glenda", "same");
        Process otherGroup = kernel.ProcessFactory.Create(kernel, 102, parent.Pid, otherGroups, "glenda", "other");
        ulong bound = (await parent.StatAsync("/dev")).Qid.Path;

        Assert.Equal(bound, (await sameGroup.StatAsync("/n")).Qid.Path);
        Assert.NotEqual(bound, (await otherGroup.StatAsync("/n")).Qid.Path);
    }

    [Fact]
    public async Task FactoryUnknownPositiveParentLeavesTheProcessWithoutAParent()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();

        Process orphan = kernel.ProcessFactory.Create(kernel, 100, 99999, Request(init.Pid).Groups, "glenda", "child");

        Assert.Equal(99999, orphan.ParentPid);
        Assert.Null(ParentProcess(orphan));
    }

    private static object? VProcessParentId(Process process)
    {
        object vprocess = typeof(Process).GetField("process", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(process)!;
        return vprocess.GetType().GetProperty("ParentId")!.GetValue(vprocess);
    }

    private static Process? ParentProcess(Process process)
        => (Process?)typeof(Process).GetField("parent", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(process);

    private static async ValueTask<string> KillWithConfigureAwaitFalseAsync(Process target, string note)
    {
        target.PostNote(note);
        return await target.WaitForExitAsync().ConfigureAwait(false);
    }

    private static int PostsWhile(Func<Task> action)
    {
        var context = new RecordingContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            action().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return context.Posts;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static ProcessSpawnRequest Request(long parent) => new(
        parent,
        RforkFlags.Proc,
        "glenda",
        "child",
        new ProcessGroupIds("ns", "fd", "env", parent));

    private sealed class RecordingContext : SynchronizationContext
    {
        private int posts;

        public int Posts => posts;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref posts);
            d(state);
        }
    }
}
