using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasmMeterTests
{
    [Fact]
    public void TheCallAfterTheLimitEndsTheProcess()
    {
        var meter = new WasmMeter(new WasmLimits(2, 100));
        meter.Call();
        meter.Call();

        WasmLimitException error = Assert.Throws<WasmLimitException>(meter.Call);

        Assert.Equal("host-call-limit", error.Status);
    }

    [Fact]
    public void BytesMayFillTheLimitExactlyAndTheNextByteDoesNot()
    {
        var meter = new WasmMeter(new WasmLimits(100, 100));
        meter.Bytes(100);

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => meter.Bytes(1));

        Assert.Equal("io-limit", error.Status);
    }

    [Fact]
    public void TheCountersDoNotReset()
    {
        var meter = new WasmMeter(new WasmLimits(2, 100));
        meter.Call();
        meter.Bytes(100);
        meter.Call();

        Assert.Throws<WasmLimitException>(meter.Call);
        Assert.Throws<WasmLimitException>(() => meter.Bytes(1));
    }
}
