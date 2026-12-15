using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class ReapTests
{
    [Fact]
    public async Task AKillNoteBeforeTheReaperIsRegisteredReapsWhenItRegisters()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.True(init.PostNote("kill"));
        Assert.False(init.IsReaped());

        init.SetReaper(note =>
        {
            Assert.Equal("kill", note);
            fired.SetResult();
            return Task.CompletedTask;
        });

        await fired.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(init.IsReaped());
    }

    [Fact]
    public async Task SettingTheReaperAfterAReapRunsItAtOnce()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await init.ReapAsync("kill");
        init.SetReaper(_ =>
        {
            fired.SetResult();
            return Task.CompletedTask;
        });

        await fired.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(init.IsReaped());
    }

    [Fact]
    public async Task ReaperDoesNotRunWithoutAReap()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fired = 0;

        init.SetReaper(_ =>
        {
            fired++;
            return Task.CompletedTask;
        });
        await Task.Delay(20);

        Assert.Equal(0, fired);
        Assert.False(init.IsReaped());
    }

    [Fact]
    public async Task KillNoteWithAReaperReapsWithoutQueueing()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var fired = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        init.SetReaper(note =>
        {
            fired.SetResult(note);
            return Task.CompletedTask;
        });

        Assert.True(init.PostNote("kill"));
        Assert.Equal("kill", await fired.Task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.True(init.IsReaped());
    }

    [Fact]
    public async Task ExitingAfterAReapUsesTheReapNote()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.ReapAsync("reaped");

        ExitException error = Assert.Throws<ExitException>(() => init.Exits(null));

        Assert.Equal("reaped", error.Message);
    }

    [Fact]
    public async Task ReapingTwiceRunsTheReaperOnce()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fired = 0;
        init.SetReaper(_ =>
        {
            fired++;
            return Task.CompletedTask;
        });

        await init.ReapAsync("kill");
        await init.ReapAsync("kill");

        Assert.Equal(1, fired);
    }
}
