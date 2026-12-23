using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using WebAssembly.Runtime;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class Preview1HostTests
{
    [Theory]
    [InlineData("file does not exist", (int)Errno.Noent)]
    [InlineData("file already exists", (int)Errno.Exist)]
    [InlineData("permission denied", (int)Errno.Acces)]
    [InlineData("file is a directory", (int)Errno.Isdir)]
    [InlineData("not a directory", (int)Errno.Notdir)]
    [InlineData("file system full", (int)Errno.Nospc)]
    [InlineData("mounted directory forbids creation: 'new'", (int)Errno.Rofs)]
    [InlineData("i/o timeout", (int)Errno.Io)]
    [InlineData("anything else", (int)Errno.Io)]
    public void KernelErrorsBecomePreview1Errnos(string error, int errno)
        => Assert.Equal((Errno)errno, Preview1Host.Map(error));

    [Fact]
    public void TheResourceFullErrorIsTheKernelsOwnString()
        => Assert.Equal(Errors.NoSpace, "file system full");

    [Fact]
    public async Task PreopensComeInDescriptorOrder()
    {
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int first = await process.CreateAsync(
            "/tmp/first",
            NinePConstants.OREAD,
            (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        int second = await process.CreateAsync(
            "/tmp/second",
            NinePConstants.OREAD,
            (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        var directories = new HeldDirectories(process);

        await directories.FindPreopensAsync();

        Assert.Equal([(first, "/tmp/first"), (second, "/tmp/second")], directories.Preopens);
    }

    [Fact]
    public async Task SchedYieldConsumesAHostCall()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await HostAsync(memory, new WasmLimits(HostCalls: 0));

        WasmLimitException error = Assert.Throws<WasmLimitException>(
            () => ((Func<int>)host.Function("sched_yield"))());

        Assert.Equal("host-call-limit", error.Status);
    }

    [Fact]
    public async Task UnsupportedPathCallsConsumeAHostCall()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await HostAsync(memory, new WasmLimits(HostCalls: 0));

        var link = (Func<int, int, int, int, int, int, int, int>)host.Function("path_link");
        var symlink = (Func<int, int, int, int, int, int>)host.Function("path_symlink");
        var readlink = (Func<int, int, int, int, int, int, int>)host.Function("path_readlink");

        Assert.Equal("host-call-limit", Assert.Throws<WasmLimitException>(() => link(0, 0, 0, 0, 0, 0, 0)).Status);
        Assert.Equal("host-call-limit", Assert.Throws<WasmLimitException>(() => symlink(0, 0, 0, 0, 0)).Status);
        Assert.Equal("host-call-limit", Assert.Throws<WasmLimitException>(() => readlink(0, 0, 0, 0, 0, 0)).Status);
    }

    [Fact]
    public async Task ProcExitConsumesAHostCall()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await HostAsync(memory, new WasmLimits(HostCalls: 0));

        WasmLimitException error = Assert.Throws<WasmLimitException>(
            () => ((Action<int>)host.Function("proc_exit"))(0));

        Assert.Equal("host-call-limit", error.Status);
    }

    [Fact]
    public async Task RandomGetMetersItsRequestedLength()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await HostAsync(memory, new WasmLimits(IoBytes: 0));

        var random = (Func<int, int, int>)host.Function("random_get");

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => random(0, 1));

        Assert.Equal("io-limit", error.Status);
    }

    [Fact]
    public async Task PathCallsMeterThePathLength()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await HostAsync(memory, new WasmLimits(IoBytes: 0));

        var get = (Func<int, int, int, int, int, int>)host.Function("path_filestat_get");

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => get(0, 0, 0, 1, 16));

        Assert.Equal("io-limit", error.Status);
    }

    [Fact]
    public async Task ReadDirectoryMetersItsBufferLength()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int directory = await process.CreateAsync(
            "/tmp/d",
            NinePConstants.OREAD,
            (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        var host = new Preview1Host(process, TimeProvider.System, new WasmLimits(IoBytes: 0));
        host.Attach(memory);

        var readdir = (Func<int, int, int, long, int, int>)host.Function("fd_readdir");

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => readdir(directory, 16, 1, 0, 32));

        Assert.Equal("io-limit", error.Status);
    }

    [Fact]
    public async Task WriteMetersTheSumOfItsBuffers()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int file = await process.CreateAsync("/tmp/f", NinePConstants.OWRITE, 0b110_110_110);
        Vector(memory, 0x400, 0x1000, 0x2000, 10);
        var host = new Preview1Host(process, TimeProvider.System, new WasmLimits(IoBytes: 10));
        host.Attach(memory);

        var write = (Func<int, int, int, int, int>)host.Function("fd_write");

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => write(file, 0x400, 2, 0x3000));

        Assert.Equal("io-limit", error.Status);
    }

    [Fact]
    public async Task ReadMetersTheSumOfItsBuffers()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int file = await process.CreateAsync("/tmp/f", NinePConstants.OWRITE, 0b110_110_110);
        await process.WriteAsync(file, new byte[20]);
        await process.CloseAsync(file);
        int reading = await process.OpenAsync("/tmp/f", NinePConstants.OREAD);
        Vector(memory, 0x400, 0x1000, 0x2000, 10);
        var host = new Preview1Host(process, TimeProvider.System, new WasmLimits(IoBytes: 10));
        host.Attach(memory);

        var read = (Func<int, int, int, int, int>)host.Function("fd_read");

        WasmLimitException error = Assert.Throws<WasmLimitException>(() => read(reading, 0x400, 2, 0x3000));

        Assert.Equal("io-limit", error.Status);
    }

    [Theory]
    [InlineData(Errors.BadFd, (int)Errno.Badf)]
    [InlineData(Errors.NotSupported, (int)Errno.Notsup)]
    [InlineData(Errors.IsDirectory, (int)Errno.Isdir)]
    [InlineData(Errors.NegativeOffset, (int)Errno.Inval)]
    [InlineData(Errors.TooLong, (int)Errno.Nametoolong)]
    [InlineData(Errors.BlankName, (int)Errno.Inval)]
    [InlineData(Errors.NoSpace, (int)Errno.Nospc)]
    [InlineData("has children", (int)Errno.Notempty)]
    public void EveryExactTableEntryMaps(string error, int errno)
        => Assert.Equal((Errno)errno, Preview1Host.Map(error));

    private static async Task<Preview1Host> HostAsync(UnmanagedMemory memory, WasmLimits limits)
    {
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var host = new Preview1Host(process, TimeProvider.System, limits);
        host.Attach(memory);
        return host;
    }

    private static void Vector(UnmanagedMemory memory, uint vector, uint first, uint second, uint length)
    {
        var guest = new GuestMemory(memory);
        guest.WriteUInt32(vector, first);
        guest.WriteUInt32(vector + 4, length);
        guest.WriteUInt32(vector + 8, second);
        guest.WriteUInt32(vector + 12, length);
        guest.Write(first, new byte[length]);
        guest.Write(second, new byte[length]);
    }
}
