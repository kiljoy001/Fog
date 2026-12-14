using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>A reaped helper keeps kill even when its late trap or exit says otherwise.</summary>
public sealed class WasmHelperStatusTests
{
    [Theory]
    [InlineData(true, 134, "wasm-trap: kill", "kill")]
    [InlineData(true, 125, "wasm-limit: timeout", "kill")]
    [InlineData(true, 3, "", "kill")]
    [InlineData(false, 134, "wasm-trap: unreachable", "wasm-trap: unreachable")]
    [InlineData(false, 125, "wasm-limit: io-limit", "io-limit")]
    [InlineData(false, 0, "", "")]
    [InlineData(false, 3, "", "wasm-exit 3")]
    public void AReapedStatusWinsOverTheHelperExit(bool reaped, int exitCode, string error, string expected)
        => Assert.Equal(expected, WasmHelper.Status(reaped, exitCode, error));
}
