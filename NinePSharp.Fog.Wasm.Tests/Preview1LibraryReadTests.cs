using NinePSharp.Fog.Kernel;
using WebAssembly;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class Preview1LibraryReadTests
{
    [Theory]
    [InlineData("hang-table-length.wasm")]
    [InlineData("hang-type-count.wasm")]
    [InlineData("hang-code-size.wasm")]
    public async Task AnImplausibleModuleIsRefusedBeforeTheLibraryReadsIt(string fixture)
    {
        byte[] image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int reads = 0;

        var refused = Assert.Throws<SyscallException>(() => Preview1Module.Load(
            image,
            process,
            TimeProvider.System,
            stream =>
            {
                reads++;
                throw new InvalidOperationException("an implausible image reached the library");
            }));

        Assert.Equal("exec header invalid", refused.Message);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task AValidModuleReachesTheLibrary()
    {
        byte[] image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hello.wasm"));
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int reads = 0;

        Preview1Module.Load(
            image,
            process,
            TimeProvider.System,
            stream =>
            {
                reads++;
                return Module.ReadFromBinary(stream);
            });

        Assert.Equal(1, reads);
    }
}
