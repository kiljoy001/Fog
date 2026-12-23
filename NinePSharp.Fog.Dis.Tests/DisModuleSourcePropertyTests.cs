using FsCheck.Xunit;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests;

// Dis.md "Modules come from the namespace": load's module source reads a file whole through the
// process up to a limit, refuses a longer one with readmod's text, and leaves no descriptor open.
public sealed class DisModuleSourcePropertyTests
{
    [Property(MaxTest = 60)]
    public bool AFileIsReadWholeUpToTheLimitAndRefusedPastIt(int seed)
    {
        var random = new Random(seed);
        byte[] data = new byte[random.Next(0, (3 * 8192) + 17)];
        random.NextBytes(data);
        int limit = random.Next(0, 2) == 0 ? data.Length + random.Next(0, 3) : Math.Max(0, data.Length - 1 - random.Next(0, 8192));

        Process process = Boot();
        process.CloseAsync(process.CreateAsync("/probe", NinePConstants.OWRITE, 0b110_110_110).AsTask().GetAwaiter().GetResult()).AsTask().GetAwaiter().GetResult();
        int fd = process.CreateAsync("/m.dis", NinePConstants.OWRITE, 0b110_110_110).AsTask().GetAwaiter().GetResult();
        process.WriteAsync(fd, data).AsTask().GetAwaiter().GetResult();
        process.CloseAsync(fd).AsTask().GetAwaiter().GetResult();
        int next = NextFd(process);

        bool result;
        try
        {
            byte[] read = DisModuleSource.ReadAsync(process, "/m.dis", limit).GetAwaiter().GetResult();
            result = data.Length <= limit && read.AsSpan().SequenceEqual(data);
        }
        catch (SyscallException error)
        {
            result = data.Length > limit && error.Message == DisModuleSource.TooLong;
        }

        return result && NextFd(process) == next;
    }

    [Fact]
    public async Task AFileTheNamespaceLacksIsTheKernelsErrorInInfernosOrderAndLeavesNoDescriptor()
    {
        Process process = Boot();
        await process.CloseAsync(await process.CreateAsync("/probe", NinePConstants.OWRITE, 0b110_110_110));
        int next = NextFd(process);
        string expected = (await Assert.ThrowsAsync<SyscallException>(async () => await process.OpenAsync("/no/such.dis", NinePConstants.OREAD))).Message;

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(() => DisModuleSource.ReadAsync(process, "/no/such.dis", 1 << 20));

        // The kernel's file does not exist: '/no', named as far as its walk went, as Inferno names it.
        Assert.Equal("file does not exist: '/no'", expected);
        Assert.Equal("'/no' file does not exist", error.Message);
        Assert.Equal(next, NextFd(process));
    }

    private static Process Boot()
        => FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync().GetAwaiter().GetResult();

    // The descriptor the next open gets: the same before and after a read proves the read closed
    // what it opened.
    private static int NextFd(Process process)
    {
        int fd = process.OpenAsync("/probe", NinePConstants.OREAD).AsTask().GetAwaiter().GetResult();
        process.CloseAsync(fd).AsTask().GetAwaiter().GetResult();
        return fd;
    }
}
