using System.Globalization;
using FsCheck;
using FsCheck.Fluent;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasmPreambleTests
{
    private static readonly byte[] Core = [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00];
    private static readonly byte[] Component = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];

    [Fact]
    public void TheCorePreambleIsACoreModule() => Assert.Equal(WasmPreamble.Form.CoreModule, WasmPreamble.Classify(Core));

    [Fact]
    public void TheComponentPreambleIsAComponent() => Assert.Equal(WasmPreamble.Form.Component, WasmPreamble.Classify(Component));

    [Fact]
    public void AShortFileWithoutTheMagicIsNotWasm() => Assert.Equal(WasmPreamble.Form.None, WasmPreamble.Classify([0x00, 0x61]));

    [Fact]
    public void AFileWithTheMagicCutInsideThePreambleIsInvalid()
        => Assert.Equal(WasmPreamble.Form.Invalid, WasmPreamble.Classify(Core.AsSpan(0, 6)));

    [Theory]
    [InlineData("00 61 73 6d 02 00 00 00")]
    [InlineData("00 61 73 6d 0d 00 00 00")]
    [InlineData("00 61 73 6d 0d 00 01 01")]
    [InlineData("00 61 73 6d 01 00 01 00")]
    public void AnyOtherVersionOrLayerIsInvalid(string bytes)
        => Assert.Equal(WasmPreamble.Form.Invalid, WasmPreamble.Classify(Parse(bytes)));

    [Fact]
    public void AnyBytesAreClassifiedOnlyByTheTwoExactPreambles()
        => Prop.ForAll(
                Gen.Choose(0, 255).Select(value => (byte)value).ArrayOf().ToArbitrary(),
                bytes =>
                {
                    WasmPreamble.Form form = WasmPreamble.Classify(bytes);
                    if (bytes.AsSpan().SequenceEqual(Core))
                    {
                        return form == WasmPreamble.Form.CoreModule;
                    }

                    if (bytes.AsSpan().SequenceEqual(Component))
                    {
                        return form == WasmPreamble.Form.Component;
                    }

                    return bytes.Length >= 4 && bytes.AsSpan(0, 4).SequenceEqual(Core.AsSpan(0, 4))
                        ? form == WasmPreamble.Form.Invalid
                        : form == WasmPreamble.Form.None;
                })
            .Check(Config.QuickThrowOnFailure.WithMaxTest(1000));

    private static byte[] Parse(string bytes)
        => [.. bytes.Split(' ').Select(b => byte.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];
}
