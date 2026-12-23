using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>The loader keys the helper it starts under its configured owner.</summary>
public sealed class WasmLoaderOwnerTests
{
    [Fact]
    public async Task ALoaderWithACustomOwnerRegistersTheHelperUnderIt()
    {
        string owner = "owner-" + Guid.NewGuid().ToString("N");
        await RunUnderOwnerAsync(owner, owner);
    }

    [Fact]
    public async Task ALoaderWithoutAnOwnerUsesTheLocalOwner()
    {
        await RunUnderOwnerAsync(null, "local");
    }

    private static async Task RunUnderOwnerAsync(string? owner, string expected)
    {
        var store = new RamFs("ram", "#R", "none", clock: TimeProvider.System);
        var loader = new WasmLoader(
            TimeProvider.System,
            helperPath: Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll"),
            owner: owner);
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), store, store.Root, "none", loader.LoadAsync);
        Process init = await kernel.BootAsync();
        int fd = await init.CreateAsync("/bin/report", NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "spin-ready.wasm")));
        await init.CloseAsync(fd);
        Process child = init.ForkProcess(RforkFlags.Fdg, async process => await process.ExecAsync("/bin/report", ["report"]));
        try
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                if (WasmHelper.RunningIdsOf(expected).Count > 0)
                {
                    return;
                }

                await Task.Delay(50);
            }

            Assert.Fail($"the helper was not registered under {expected}");
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            try
            {
                child.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
