using NinePSharp.Fog.Wasm;
using WebAssembly.Runtime;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasiCliTests
{
    [Fact]
    public void ArgumentsLowerAndLiftAsAListOfStrings()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 1024;

        (int Pointer, int Length) list = WasiCli.Arguments(["report", "daily"], canonical, (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal(["report", "daily"], WasiCli.LiftArguments(canonical, list.Pointer, list.Length));
    }

    [Fact]
    public void StdoutWritesTheGivenBytes()
    {
        var output = new MemoryStream();

        WasiCli.WriteStdout(output, "hello"u8);

        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }
}
