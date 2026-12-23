using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class HeldDirectoriesTests
{
    [Fact]
    public async Task PreopensAreListedInDescriptorOrder()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int first = await init.OpenAsync("/", NinePConstants.OREAD);
        int second = await init.OpenAsync("/tmp", NinePConstants.OREAD);
        var held = new HeldDirectories(init);

        await held.FindPreopensAsync();

        Assert.True(held.Preopens.Count >= 2);
        Assert.Equal(held.Preopens.OrderBy(preopen => preopen.Fd).Select(preopen => preopen.Fd), held.Preopens.Select(preopen => preopen.Fd));
        Assert.Contains(held.Preopens, preopen => preopen.Fd == first && preopen.Name == "/");
        Assert.Contains(held.Preopens, preopen => preopen.Fd == second && preopen.Name == "/tmp");
        Assert.True(held.Holds(first));
        Assert.Null(held.Preopen(second + 1));
    }
}
