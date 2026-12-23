using System.Reflection;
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
        FormatException error = Assert.Throws<FormatException>(() => canonical.LiftVariant(8192));
        Assert.Equal("bad variant tag", error.Message);
        Assert.Equal("bad variant tag", Assert.Throws<FormatException>(() => canonical.LowerVariant(new CanonicalVariant(2, "bad"), (_, _, _, _) => 16384)).Message);
    }

    [Fact]
    public void AllocatingAtTheStartAndTheVeryEndOfMemorySucceeds()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        int start = canonical.LowerString("ab", (_, _, _, _) => 0);
        int end = canonical.LowerString("cd", (_, _, _, _) => size - 2);

        Assert.Equal("ab", canonical.LiftString(start, 2));
        Assert.Equal("cd", canonical.LiftString(end, 2));
        Assert.Equal(string.Empty, canonical.LiftString(start, 0));
    }

    [Fact]
    public void AnInvalidReallocPointerIsNamedAsTheReallocs()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        Assert.Equal("realloc returned an invalid pointer", Assert.Throws<FormatException>(() => canonical.LowerString("ab", (_, _, _, _) => -1)).Message);
        Assert.Equal("realloc returned an invalid pointer", Assert.Throws<FormatException>(() => canonical.LowerString("abcd", (_, _, _, _) => size - 2)).Message);
    }

    [Fact]
    public void ARangeOutsideMemoryIsRefused()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(-1, 2)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(0, -1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(size - 1, 2)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftList(size - 1, 2)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftVariant(size - 4)).Message);
    }

    [Fact]
    public void EveryLiftAtAnInvalidPointerIsRefused()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        Assert.Throws<FormatException>(() => canonical.LiftStringList(size - 4, 1));
        Assert.Throws<FormatException>(() => canonical.LiftStringPairList(size - 8, 1));
        Assert.Throws<FormatException>(() => canonical.LiftRecord(size - 4));
        Assert.Throws<FormatException>(() => canonical.LiftVariant(-1));
    }

    [Fact]
    public void TheStartOfMemoryIsAValidAllocation()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);

        int pointer = canonical.LowerString("a", (_, _, _, _) => 0);

        Assert.Equal("a", canonical.LiftString(pointer, 1));
    }

    [Fact]
    public void AnAllocationMayEndAtTheLastByte()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        int pointer = canonical.LowerString("a", (_, _, _, _) => size - 1);

        Assert.Equal("a", canonical.LiftString(pointer, 1));
    }

    [Fact]
    public void AnAllocationPastMemorySaysTheReallocPointerIsInvalid()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        FormatException error = Assert.Throws<FormatException>(
            () => canonical.LowerString("ab", (_, _, _, _) => size - 1));

        Assert.Equal("realloc returned an invalid pointer", error.Message);
    }

    [Fact]
    public void EmptyAndEndRangesLift()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        Assert.Equal(string.Empty, canonical.LiftString(0, 0));
        Assert.Equal(string.Empty, canonical.LiftString(size, 0));
        Assert.Empty(canonical.LiftList(size, 0));
        Assert.Empty(canonical.LiftStringList(size, 0));
        Assert.Empty(canonical.LiftStringPairList(size, 0));
    }

    [Fact]
    public void RangesPastMemoryAreRefused()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        int size = (int)memory.Size;

        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(size, 1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(size - 1, 2)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftList(size, 1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftStringList(size, 1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftStringPairList(size, 1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftRecord(size)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftVariant(size)).Message);
    }

    [Fact]
    public void NegativePointersAndLengthsAreRefused()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);

        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(-1, 1)).Message);
        Assert.Equal("guest range is outside memory", Assert.Throws<FormatException>(() => canonical.LiftString(0, -1)).Message);
    }

    [Fact]
    public void AWriteAtANonZeroOffsetLandsAtThatOffset()
    {
        var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);

        int pointer = canonical.LowerString("hello", (_, _, _, _) => 1);

        Assert.Equal("hello", canonical.LiftString(pointer, 5));
    }

    [Fact]
    public void TheTwoGiBEdgeSeparatesANegativeReallocFromTheRangeCheck()
    {
        using var memory = new UnmanagedMemory(32768, 32768);
        var canonical = new CanonicalMemory(memory);

        Assert.Equal(2147483648UL, (ulong)memory.Size);
        FormatException realloc = Assert.Throws<FormatException>(
            () => canonical.LowerString(string.Empty, (_, _, _, _) => int.MinValue));
        Assert.Equal("realloc returned an invalid pointer", realloc.Message);
        Assert.Equal(
            "guest range is outside memory",
            Assert.Throws<FormatException>(() => canonical.LiftString(int.MinValue, 0)).Message);
    }

    [Fact]
    public void TheRangeCheckRefusesAPointerPlusLengthThatOverflowsInt()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var canonical = new CanonicalMemory(memory);
        MethodInfo check = typeof(CanonicalMemory).GetMethod("Check", BindingFlags.Instance | BindingFlags.NonPublic)!;

        TargetInvocationException error = Assert.Throws<TargetInvocationException>(
            () => check.Invoke(canonical, [int.MaxValue, 1]));

        FormatException inner = Assert.IsType<FormatException>(error.InnerException);
        Assert.Equal("guest range is outside memory", inner.Message);
    }
}
