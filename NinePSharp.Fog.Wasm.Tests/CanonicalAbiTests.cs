using System.Text;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class CanonicalAbiTests
{
    [Fact]
    public void AnI32NeedsExactlyFourBytes()
    {
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftI32([1, 2, 3]));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftI32([1, 2, 3, 4, 5]));
        FormatException error = Assert.Throws<FormatException>(() => CanonicalAbi.LiftI32([1, 2, 3]));
        Assert.Equal("i32 needs four bytes", error.Message);
    }

    [Fact]
    public void TheStringAndListLimitsAreInclusiveAtTheBoundary()
    {
        string maximum = new('a', CanonicalAbi.MaxStringBytes);
        byte[] list = new byte[CanonicalAbi.MaxListBytes];

        Assert.Equal(maximum, CanonicalAbi.LiftString(CanonicalAbi.LowerString(maximum)));
        FormatException stringError = Assert.Throws<FormatException>(() => CanonicalAbi.LowerString(maximum + "a"));
        Assert.Equal("string too long", stringError.Message);

        Assert.Equal(list, CanonicalAbi.LowerList(list));
        Assert.Equal(list, CanonicalAbi.LiftList(list));
        FormatException lowerListError = Assert.Throws<FormatException>(() => CanonicalAbi.LowerList(new byte[CanonicalAbi.MaxListBytes + 1]));
        Assert.Equal("list too long", lowerListError.Message);
        FormatException liftListError = Assert.Throws<FormatException>(() => CanonicalAbi.LiftList(new byte[CanonicalAbi.MaxListBytes + 1]));
        Assert.Equal("list too long", liftListError.Message);
    }

    [Fact]
    public void AStreamResultRefusesAnUnknownErrorAndAnOkWithAnError()
    {
        FormatException lower = Assert.Throws<FormatException>(() => CanonicalAbi.LowerStreamResult(false, 2));
        Assert.Equal("bad stream-error", lower.Message);
        FormatException discriminant = Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([3, 0]));
        Assert.Equal("bad stream result discriminant", discriminant.Message);
        FormatException okError = Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([0, 1]));
        Assert.Equal("ok stream result carries an error", okError.Message);
    }

    [Fact]
    public void AnOkResultLeavesThePayloadZeroAndRefusesAnOkPayload()
    {
        Assert.Equal(new byte[8], CanonicalAbi.LowerResult(true, 5));
        FormatException okPayload = Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult([0, 0, 0, 0, 1, 0, 0, 0]));
        Assert.Equal("ok result carries a payload", okPayload.Message);
        FormatException discriminant = Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult([2, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal("bad result discriminant", discriminant.Message);
    }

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
    public void ByteListsRoundTripAndObeyTheListLimit()
    {
        byte[] value = [1, 2, 3];

        Assert.Equal(value, CanonicalAbi.LiftList(CanonicalAbi.LowerList(value)));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftList(new byte[CanonicalAbi.MaxListBytes + 1]));
    }

    [Fact]
    public void AResultLiftsAndLowersItsDiscriminant()
    {
        Assert.Equal((true, 0u), CanonicalAbi.LiftResult(CanonicalAbi.LowerResult(true, 0)));
        Assert.Equal((false, 3u), CanonicalAbi.LiftResult(CanonicalAbi.LowerResult(false, 3)));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult([2, 0, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void AStreamResultUsesItsCanonicalByteDiscriminant()
    {
        Assert.Equal(new byte[] { 0, 0 }, CanonicalAbi.LowerStreamResult(true, 0));
        Assert.Equal(new byte[] { 1, 1 }, CanonicalAbi.LowerStreamResult(false, 1));
        Assert.Equal((true, (byte)0), CanonicalAbi.LiftStreamResult([0, 0]));
        Assert.Equal((false, (byte)1), CanonicalAbi.LiftStreamResult([1, 1]));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([2, 0]));
        Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([1, 2]));
    }

    [Fact]
    public void AStringAtTheMaximumLengthIsRefusedAboveIt()
    {
        string maximum = new('a', CanonicalAbi.MaxStringBytes);

        Assert.Equal(maximum, CanonicalAbi.LiftString(Encoding.UTF8.GetBytes(maximum)));
        FormatException liftError = Assert.Throws<FormatException>(() => CanonicalAbi.LiftString(Encoding.UTF8.GetBytes(maximum + "a")));
        Assert.Equal("string too long", liftError.Message);
    }

    [Fact]
    public void EveryRefusalNamesItsReason()
    {
        Assert.Equal("i32 needs four bytes", Assert.Throws<FormatException>(() => CanonicalAbi.LiftI32([1, 2, 3])).Message);
        Assert.Equal("string too long", Assert.Throws<FormatException>(() => CanonicalAbi.LowerString(new string('a', CanonicalAbi.MaxStringBytes + 1))).Message);
        Assert.Equal("string too long", Assert.Throws<FormatException>(() => CanonicalAbi.LiftString(new byte[CanonicalAbi.MaxStringBytes + 1])).Message);
        Assert.Equal("list too long", Assert.Throws<FormatException>(() => CanonicalAbi.LowerList(new byte[CanonicalAbi.MaxListBytes + 1])).Message);
        Assert.Equal("list too long", Assert.Throws<FormatException>(() => CanonicalAbi.LiftList(new byte[CanonicalAbi.MaxListBytes + 1])).Message);
        Assert.Equal("bad stream result discriminant", Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([2, 0])).Message);
        Assert.Equal("bad result discriminant", Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult([2, 0, 0, 0, 0, 0, 0, 0])).Message);
    }

    [Fact]
    public void AStringAndAListAtTheMaximumLengthAreAccepted()
    {
        string maximum = new('a', CanonicalAbi.MaxStringBytes);

        Assert.Equal(CanonicalAbi.MaxStringBytes, CanonicalAbi.LowerString(maximum).Length);
        Assert.Equal(CanonicalAbi.MaxListBytes, CanonicalAbi.LowerList(new byte[CanonicalAbi.MaxListBytes]).Length);
        Assert.Equal(CanonicalAbi.MaxListBytes, CanonicalAbi.LiftList(new byte[CanonicalAbi.MaxListBytes]).Length);
    }

    [Fact]
    public void AnOkResultWritesNoPayloadWhateverTheCode()
    {
        byte[] lowered = CanonicalAbi.LowerResult(true, 7);

        Assert.Equal(8, lowered.Length);
        Assert.Equal(0u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(lowered.AsSpan(4)));
    }

    [Fact]
    public void EveryOtherRefusalNamesItsReason()
    {
        Assert.Equal("bad stream-error", Assert.Throws<FormatException>(() => CanonicalAbi.LowerStreamResult(false, 2)).Message);
        Assert.Equal("stream result needs two bytes", Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([0])).Message);
        Assert.Equal("ok stream result carries an error", Assert.Throws<FormatException>(() => CanonicalAbi.LiftStreamResult([0, 1])).Message);
        Assert.Equal("result needs eight bytes", Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult(new byte[4])).Message);
        Assert.Equal("ok result carries a payload", Assert.Throws<FormatException>(() => CanonicalAbi.LiftResult([0, 0, 0, 0, 1, 0, 0, 0])).Message);
    }
}
