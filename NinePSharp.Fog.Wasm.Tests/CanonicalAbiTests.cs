using System.Text;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class CanonicalAbiTests
{
    [Fact]
    public void I32RoundTripsInLittleEndian()
    {
        byte[] lowered = CanonicalAbi.LowerI32(-7);

        Assert.Equal(new byte[] { 0xf9, 0xff, 0xff, 0xff }, lowered);
        Assert.Equal(-7, CanonicalAbi.LiftI32(lowered));
    }

    [Fact]
    public void Utf8StringsRoundTripAndRejectInvalidSequences()
    {
        byte[] lowered = CanonicalAbi.LowerString("héllo");

        Assert.Equal("héllo", CanonicalAbi.LiftString(lowered));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftString([0xc3, 0x28]));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftString([0xed, 0xa0, 0x80]));
    }

    [Fact]
    public void AStringAtTheMaximumLengthIsRefusedAboveIt()
    {
        string maximum = new('a', CanonicalAbi.MaxStringBytes);

        Assert.Equal(maximum, CanonicalAbi.LiftString(Encoding.UTF8.GetBytes(maximum)));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftString(Encoding.UTF8.GetBytes(maximum + "a")));
    }
}
