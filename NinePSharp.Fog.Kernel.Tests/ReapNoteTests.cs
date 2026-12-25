using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

// A note waits unless it is a kill and the process has a reaper to run, or the reaper takes every
// note, as a Dis program's does.
public sealed class ReapNoteTests
{
    [Fact]
    public async Task AKillNoteWithAReaperReapsAndANonKillNoteDoesNot()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var reaped = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        init.SetReaper(note =>
        {
            reaped.TrySetResult(note);
            return Task.CompletedTask;
        });

        Assert.True(init.PostNote("interrupt"));
        await Task.Delay(50);
        Assert.False(init.IsReaped());
        Assert.False(reaped.Task.IsCompleted);

        Assert.True(init.PostNote("kill"));
        Assert.Equal("kill", await reaped.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(init.IsReaped());
    }

    [Fact]
    public async Task AReaperOfEveryNoteReapsTheFirstNoteOnceAndNothingWaits()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var reaped = new List<string>();
        init.SetReaper(
            note =>
            {
                lock (reaped)
                {
                    reaped.Add(note);
                }

                return Task.CompletedTask;
            },
            everyNote: true);

        Assert.True(init.PostNote("hangup"));
        Assert.True(init.PostNote("interrupt"));

        Assert.True(init.IsReaped());
        Assert.Null(init.TakeNote());
        lock (reaped)
        {
            Assert.Equal(["hangup"], reaped);
        }

        Assert.Equal("hangup", Assert.Throws<ExitException>(() => init.Exits("main")).Message);
    }

    // A note posted before the reaper of every note is set is the one it reaps, and leaves none.
    [Fact]
    public async Task AReaperOfEveryNoteSetLateReapsTheNoteThatWaited()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var reaped = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(init.PostNote("hangup"));
        Assert.True(init.PostNote("alarm"));

        init.SetReaper(
            note =>
            {
                reaped.TrySetResult(note);
                return Task.CompletedTask;
            },
            everyNote: true);

        Assert.Equal("hangup", await reaped.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(init.TakeNote());
    }

    // A reaper of kill alone, set after a note that is not kill waited, leaves that note waiting.
    [Fact]
    public async Task AReaperOfKillSetLateLeavesANoteThatIsNotKillWaiting()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var reaped = new List<string>();
        Assert.True(init.PostNote("hangup"));

        init.SetReaper(note =>
        {
            lock (reaped)
            {
                reaped.Add(note);
            }

            return Task.CompletedTask;
        });

        Assert.False(init.IsReaped());
        Assert.Equal("hangup", init.TakeNote());
        lock (reaped)
        {
            Assert.Empty(reaped);
        }
    }

    // A process already reaped, given a reaper of every note, has that reaper told the note it was
    // reaped by, and no other.
    [Fact]
    public async Task AReaperOfEveryNoteSetAfterAReapIsToldTheReapNote()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.ReapAsync("kill");
        var reaped = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        init.SetReaper(
            note =>
            {
                reaped.TrySetResult(note);
                return Task.CompletedTask;
            },
            everyNote: true);

        Assert.Equal("kill", await reaped.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AKillNoteWithoutAReaperIsQueuedAndNotReaped()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();

        Assert.True(init.PostNote("kill"));

        Assert.False(init.IsReaped());
    }

    [Fact]
    public async Task ExitingAfterAReapReportsTheReapNote()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.ReapAsync("kill");

        var error = Assert.Throws<ExitException>(() => init.Exits("main"));

        Assert.Equal("kill", error.Message);
    }

    [Fact]
    public async Task ExitingWithNoStatusReportsAnEmptyStatus()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();

        var error = Assert.Throws<ExitException>(() => init.Exits(null));

        Assert.Equal(string.Empty, error.Message);
    }

    [Fact]
    public async Task WaitingForAnExitCancelsForAStillRunningProcess()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        Task<string> waiting = init.WaitForExitAsync(cancel.Token);

        Assert.Same(waiting, await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(2))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
