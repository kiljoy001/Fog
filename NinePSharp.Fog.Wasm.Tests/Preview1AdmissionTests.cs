using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class Preview1AdmissionTests
{
    // A table section whose declared length runs past the image: admission must refuse it, not
    // follow the length around the image for ever.
    [Fact]
    public Task AModuleWithAnOverlongSectionLengthIsRefused()
        => RefusedAsync("hang-table-length.wasm");

    // A type section whose declared count is far larger than the section: the parser must not try
    // to read that many types.
    [Fact]
    public Task AModuleWithAnOverlongTypeCountIsRefused()
        => RefusedAsync("hang-type-count.wasm");

    [Fact]
    public Task AModuleWithAnUnsupportedVersionIsRefused()
        => RefusedAsync("crash-version.wasm");

    [Fact]
    public Task AModuleWithAnOverlongCodeSizeIsRefused()
        => RefusedAsync("hang-code-size.wasm");

    private static async Task RefusedAsync(string fixture)
    {
        byte[] image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();

        Task<bool> load = Task.Run(() =>
        {
            try
            {
                Preview1Module.Load(
                    image,
                    process,
                    TimeProvider.System,
                    _ => throw new InvalidOperationException("an implausible image reached the library"));
                return false;
            }
            catch (SyscallException refused) when (refused.Message == "exec header invalid")
            {
                return true;
            }
        });

        Assert.True(await load.WaitAsync(TimeSpan.FromSeconds(2)), "admission did not refuse the malformed module");
    }
}
