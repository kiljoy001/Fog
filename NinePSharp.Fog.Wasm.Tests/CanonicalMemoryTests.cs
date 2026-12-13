using NinePSharp.Fog.Wasm;
using WebAssembly.Runtime;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class CanonicalMemoryTests
{
    [Fact]
    public void AStringIsAllocatedAndLiftedThroughGuestMemory()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 1024;

        int pointer = canonical.LowerString("hello", (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal("hello", canonical.LiftString(pointer, 5));
        Assert.Equal(1029, bump);
    }

    [Fact]
    public void AListIsAllocatedAndLiftedThroughGuestMemory()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 2048;

        int pointer = canonical.LowerList([1, 2, 3], (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal(new byte[] { 1, 2, 3 }, canonical.LiftList(pointer, 3));
    }

    [Fact]
    public void AListOfStringsLowersThroughGuestMemory()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 3072;

        (int Pointer, int Length) list = canonical.LowerStringList(["a", "bc"], (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal(2, list.Length);
        Assert.Equal(new[] { "a", "bc" }, canonical.LiftStringList(list.Pointer, list.Length));
    }

    [Fact]
    public void AListOfStringPairsLowersThroughGuestMemory()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 3584;

        (int Pointer, int Length) list = canonical.LowerStringPairList([("region", "north"), ("mode", "test")], (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal(2, list.Length);
        Assert.Equal([("region", "north"), ("mode", "test")], canonical.LiftStringPairList(list.Pointer, list.Length));
    }

    [Fact]
    public void ARecordLowersItsScalarStringAndListAndLiftsBack()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 4096;

        int pointer = canonical.LowerRecord(new CanonicalRecord(7, "seven", [4, 5]), (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        CanonicalRecord lifted = canonical.LiftRecord(pointer);
        Assert.Equal(7, lifted.Number);
        Assert.Equal("seven", lifted.Text);
        Assert.Equal(new byte[] { 4, 5 }, lifted.Bytes);
    }

    [Fact]
    public void AVariantLiftsItsTagAndStringAndRefusesAnotherTag()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int bump = 8192;

        int pointer = canonical.LowerVariant(new CanonicalVariant(1, "bad"), (_, _, _, size) =>
        {
            int at = bump;
            bump += size;
            return at;
        });

        Assert.Equal(new CanonicalVariant(1, "bad"), canonical.LiftVariant(pointer));
        memory.Fill(8192u, 2u, 4u);
        Assert.Throws<FormatException>(() => canonical.LiftVariant(8192));
    }
}
