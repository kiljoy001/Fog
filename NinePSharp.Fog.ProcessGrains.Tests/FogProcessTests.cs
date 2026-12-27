using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-002 to PG-009 and PG-011 to PG-014: the process lifecycle without a silo.</summary>
public sealed class FogProcessTests
{
    [Fact]
    public void SpawnedMovesToRunning()
    {
        FogProcess process = New(ProcessPhase.Spawned);

        Assert.True(process.TryTransition(ProcessPhase.Running));
        Assert.Equal(ProcessPhase.Running, process.Phase);
    }

    [Fact]
    public void RunningDoesNotMoveBackToSpawned()
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.False(process.TryTransition(ProcessPhase.Spawned));
        Assert.Equal(ProcessPhase.Running, process.Phase);
    }

    [Fact]
    public void ATerminalPhaseNeverChanges()
    {
        FogProcess process = New(ProcessPhase.Exited, "done");

        Assert.False(process.TryTransition(ProcessPhase.Running));
        Assert.Equal(ProcessPhase.Exited, process.Phase);
        Assert.Equal("done", process.TerminalStatus);
    }

    [Fact]
    public void SpawnKeepsTheRequestedParentAndGroups()
    {
        var groups = new ProcessGroupIds("ns", "fd", "env", 42);
        var request = new ProcessSpawnRequest(42, RforkFlags.Proc, "glenda", "child", groups);

        FogProcess process = FogProcess.Spawn(request);

        Assert.True(process.Pid > 0);
        Assert.Equal(42, process.ParentPid);
        Assert.Equal(groups, process.Groups);
        Assert.Equal(ProcessPhase.Spawned, process.Phase);
    }

    [Fact]
    public async Task ARefusedLoaderLeavesTheProcessUnchanged()
    {
        FogProcess process = New(ProcessPhase.Running);
        process.State.Text = "before";
        process.State.DescriptorCount = 3;
        long epoch = process.ExecEpoch;

        bool committed = await process.ExecAsync("/bin/bad", ["bad"], (_, _, _) => ValueTask.FromResult<ProgramMain?>(null));

        Assert.False(committed);
        Assert.Equal("before", process.Text);
        Assert.Equal(3, process.DescriptorCount);
        Assert.Equal(epoch, process.ExecEpoch);
        Assert.Equal(ProcessPhase.Running, process.Phase);
    }

    [Fact]
    public async Task ASuccessfulExecReplacesTextAndArgv()
    {
        FogProcess process = New(ProcessPhase.Running);
        ProgramMain program = (_, _) => Task.CompletedTask;

        bool committed = await process.ExecAsync("/bin/echo", ["echo", "hi"], (_, _, _) => ValueTask.FromResult<ProgramMain?>(program));

        Assert.True(committed);
        Assert.Equal("echo", process.Text);
        Assert.Equal(new[] { "echo", "hi" }, process.Argv);
        Assert.Equal(1, process.ExecEpoch);
        Assert.Equal(ProcessPhase.Running, process.Phase);
    }

    [Fact]
    public void ExitWritesTheTerminalStatusOnce()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Exit("main");
        process.Exit("other");

        Assert.Equal(ProcessPhase.Exited, process.Phase);
        Assert.Equal("main", process.TerminalStatus);
    }

    [Fact]
    public void FailWritesTheTerminalStatusOnce()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Fail("sys: silo lost");
        process.Exit("main");

        Assert.Equal(ProcessPhase.Failed, process.Phase);
        Assert.Equal("sys: silo lost", process.TerminalStatus);
    }

    [Fact]
    public async Task WaitReturnsOneMessageForEachChild()
    {
        FogProcess process = New(ProcessPhase.Running);
        process.RegisterChild(101);
        process.RegisterChild(102);
        process.Deliver(new Waitmsg(101, "one"));
        process.Deliver(new Waitmsg(102, "two"));

        Waitmsg first = await process.WaitAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Waitmsg second = await process.WaitAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new long[] { 101, 102 }, new[] { first.Pid, second.Pid });
        Assert.Equal(new[] { "one", "two" }, new[] { first.Message, second.Message });
        SyscallException none = await Assert.ThrowsAsync<SyscallException>(() => process.WaitAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("no child", none.Message);
    }

    [Fact]
    public void KillEndsTheProcess()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Kill();

        Assert.Equal(ProcessPhase.Killed, process.Phase);
        Assert.Equal("kill", process.TerminalStatus);
    }

    [Fact]
    public void PostNoteKeepsTheNoteForAHandler()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.PostNote("alarm");

        Assert.Contains("alarm", process.PendingNotes);
        Assert.Equal(ProcessPhase.Running, process.Phase);
    }

    [Fact]
    public async Task ExecAfterTerminalDoesNothing()
    {
        FogProcess process = New(ProcessPhase.Exited, "done");
        ProgramMain program = (_, _) => Task.CompletedTask;

        bool committed = await process.ExecAsync("/bin/echo", ["echo"], (_, _, _) => ValueTask.FromResult<ProgramMain?>(program));

        Assert.False(committed);
        Assert.Equal("done", process.TerminalStatus);
        Assert.Equal(0, process.ExecEpoch);
    }

    [Fact]
    public void TheParentMayWaitAndKill()
    {
        FogProcess process = New(ProcessPhase.Running, parentPid: 42);

        Assert.True(process.CanWait(42, "someone-else"));
        Assert.True(process.CanKill(42, "someone-else"));
    }

    [Fact]
    public void TheSameUserMayWaitAndKill()
    {
        FogProcess process = New(ProcessPhase.Running, parentPid: 42, user: "glenda");

        Assert.True(process.CanWait(99, "glenda"));
        Assert.True(process.CanKill(99, "glenda"));
    }

    [Fact]
    public void AForeignUserMayNotWaitOrKill()
    {
        FogProcess process = New(ProcessPhase.Running, parentPid: 42, user: "glenda");

        Assert.False(process.CanWait(99, "eve"));
        Assert.False(process.CanKill(99, "eve"));
    }

    [Fact]
    public void PinRecordsTheHostSilo()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Pin("silo-1");

        Assert.True(process.Pinned);
        Assert.Equal("silo-1", process.HostSilo);
    }

    [Fact]
    public void DeactivationWhileRunningIsAFailure()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.OnDeactivated();

        Assert.Equal(ProcessPhase.Failed, process.Phase);
        Assert.False(string.IsNullOrEmpty(process.TerminalStatus));
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void RunningMovesToEachTerminalPhase(ProcessPhase next)
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.True(process.TryTransition(next));
        Assert.Equal(next, process.Phase);
    }

    [Fact]
    public async Task ExecRefusedAtCommitLeavesTheProcessTerminal()
    {
        FogProcess process = New(ProcessPhase.Running);
        ProgramMain program = (_, _) => Task.CompletedTask;

        bool committed = await process.ExecAsync(
            "/bin/x",
            ["x"],
            (running, _, _) =>
            {
                running.Kill();
                return ValueTask.FromResult<ProgramMain?>(program);
            });

        Assert.False(committed);
        Assert.Equal(ProcessPhase.Killed, process.Phase);
    }

    [Fact]
    public void CommitExecOnATerminalProcessIsRefused()
    {
        FogProcess process = New(ProcessPhase.Exited, "done");

        Assert.False(process.CommitExec("/bin/x", ["x"]));
        Assert.Equal("done", process.TerminalStatus);
    }

    [Fact]
    public void ExitWithNoStatusStoresAnEmptyStatus()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Exit(null!);

        Assert.Equal(string.Empty, process.TerminalStatus);
    }

    [Fact]
    public void FailWithNoStatusStoresAnEmptyStatus()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.Fail(null!);

        Assert.Equal(string.Empty, process.TerminalStatus);
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void ExitOnATerminalPhaseKeepsTheFirstStatus(ProcessPhase phase)
    {
        FogProcess process = New(phase, "first");

        process.Exit("second");

        Assert.Equal("first", process.TerminalStatus);
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void FailOnATerminalPhaseKeepsTheFirstStatus(ProcessPhase phase)
    {
        FogProcess process = New(phase, "first");

        process.Fail("second");

        Assert.Equal("first", process.TerminalStatus);
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void KillOnATerminalPhaseKeepsTheFirstStatus(ProcessPhase phase)
    {
        FogProcess process = New(phase, "first");

        process.Kill();

        Assert.Equal("first", process.TerminalStatus);
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void PostNoteOnATerminalPhaseKeepsTheFirstStatus(ProcessPhase phase)
    {
        FogProcess process = New(phase, "first");

        process.PostNote("alarm");

        Assert.Equal("first", process.TerminalStatus);
        Assert.DoesNotContain("alarm", process.PendingNotes);
    }

    [Theory]
    [InlineData(ProcessPhase.Exited)]
    [InlineData(ProcessPhase.Killed)]
    [InlineData(ProcessPhase.Failed)]
    public void PinOnATerminalPhaseKeepsTheProcessUnpinned(ProcessPhase phase)
    {
        FogProcess process = New(phase, "first");

        process.Pin("silo-1");

        Assert.False(process.Pinned);
        Assert.Null(process.HostSilo);
    }

    [Fact]
    public void PostNoteKillEndsTheProcess()
    {
        FogProcess process = New(ProcessPhase.Running);

        process.PostNote("kill");

        Assert.Equal(ProcessPhase.Killed, process.Phase);
        Assert.Equal("kill", process.TerminalStatus);
        Assert.DoesNotContain("kill", process.PendingNotes);
    }

    [Fact]
    public async Task ExecRejectsANullLoader()
    {
        FogProcess process = New(ProcessPhase.Running);

        await Assert.ThrowsAsync<ArgumentNullException>(() => process.ExecAsync("/bin/x", ["x"], null!).AsTask());
    }

    [Fact]
    public async Task ExecHonoursCancellationBeforeTheLoaderRuns()
    {
        FogProcess process = New(ProcessPhase.Running);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool called = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.ExecAsync(
            "/bin/x",
            ["x"],
            (_, _, _) =>
            {
                called = true;
                return ValueTask.FromResult<ProgramMain?>(null);
            },
            cancelled.Token).AsTask());

        Assert.False(called);
    }

    [Fact]
    public void CommitExecRejectsInvalidArguments()
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.Throws<ArgumentException>(() => process.CommitExec(string.Empty, ["x"]));
        Assert.Throws<ArgumentNullException>(() => process.CommitExec("/bin/x", null!));
        SyscallException empty = Assert.Throws<SyscallException>(() => process.CommitExec("/bin/x", []));
        Assert.Equal("bad argument", empty.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RegisterChildRejectsANonPositivePid(long pid)
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.Throws<ArgumentOutOfRangeException>(() => process.RegisterChild(pid));
    }

    [Fact]
    public void AProcessNeedsItsState()
    {
        Assert.Throws<ArgumentNullException>(() => new FogProcess(null!));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task AMessageIsInTheStateUntilItIsWaitedForUnlessTheProcessIsSecret(bool secret, int kept)
    {
        var process = new FogProcess(new FogProcessState { Pid = 1, Phase = ProcessPhase.Running, Secret = secret });
        process.RegisterChild(101);
        process.Deliver(new Waitmsg(101, "one"));
        Assert.Equal(kept, process.State.Waits.Count);

        Waitmsg waited = await process.WaitAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new Waitmsg(101, "one"), waited);
        Assert.Empty(process.State.Waits);
    }

    [Fact]
    public void DeliverRejectsANullMessage()
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.Throws<ArgumentNullException>(() => process.Deliver(null!));
    }

    [Fact]
    public void PostNoteRejectsANullNote()
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.Throws<ArgumentNullException>(() => process.PostNote(null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void PinRejectsABlankSilo(string? silo)
    {
        FogProcess process = New(ProcessPhase.Running);

        Assert.ThrowsAny<ArgumentException>(() => process.Pin(silo!));
    }

    [Fact]
    public void SpawnRejectsANullRequest()
    {
        Assert.Throws<ArgumentNullException>(() => FogProcess.Spawn(null!));
    }

    private static FogProcess New(
        ProcessPhase phase,
        string? status = null,
        long parentPid = 42,
        string user = "glenda")
        => new(new FogProcessState
        {
            Pid = 100,
            ParentPid = parentPid,
            Phase = phase,
            TerminalStatus = status,
            User = user,
            Text = "before",
            NamespaceGroupId = "ns",
            DescriptorGroupId = "fd",
            EnvironmentGroupId = "env",
            NoteGroupId = parentPid,
        });
}
