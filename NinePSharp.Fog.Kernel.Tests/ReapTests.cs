using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class ReapTests
{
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
}
