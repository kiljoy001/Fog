using WebAssembly.Runtime;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class GuestMemoryTests
{
    [Fact]
    public void AReachThatEndsAtTheLastByteIsInside()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var guest = new GuestMemory(memory);

        guest.Check(memory.Size - 1, 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AReachPastTheLastByteIsAFault(uint length)
    {
        using var memory = new UnmanagedMemory(1, 1);
        var guest = new GuestMemory(memory);

        Assert.Throws<GuestFaultException>(() => guest.Check(memory.Size, length));
    }

    [Fact]
    public void AReachThatWouldWrapIsAFault()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var guest = new GuestMemory(memory);

        Assert.Throws<GuestFaultException>(() => guest.Check(uint.MaxValue, 2));
    }

    [Fact]
    public void AnEmptyReachAtTheEndIsInside()
    {
        using var memory = new UnmanagedMemory(1, 1);
        var guest = new GuestMemory(memory);

        guest.Check(memory.Size, 0);
    }
}
