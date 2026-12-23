using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using WebAssembly.Runtime;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

// Every import a guest can reach spends its call and its bytes, including the ones that answer
// without a kernel call (a yield, an unsupported link, proc_exit), and every vector is charged its
// whole length rather than its longest buffer.
public sealed class Preview1MeterTests
{
    [Fact]
    public async Task TheImportsThatBypassTheCallHelperStillCountTheirCalls()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await Host(memory, new WasmLimits(0, long.MaxValue));

        Assert.Throws<WasmLimitException>(() => ((Func<int>)host.Function("sched_yield"))());
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int, int, int, int, int>)host.Function("path_link"))(0, 0, 0, 0, 0, 0, 0));
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int, int, int>)host.Function("path_symlink"))(0, 0, 0, 0, 0));
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int, int, int, int>)host.Function("path_readlink"))(0, 0, 0, 0, 0, 0));
        Assert.Throws<WasmLimitException>(() => ((Action<int>)host.Function("proc_exit"))(0));
    }

    [Fact]
    public async Task ASuccessfulYieldSpendsOneCall()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Preview1Host host = await Host(memory, new WasmLimits(1, long.MaxValue));

        Assert.Equal(0, ((Func<int>)host.Function("sched_yield"))());
        Assert.Throws<WasmLimitException>(() => ((Func<int>)host.Function("sched_yield"))());
    }

    [Fact]
    public async Task ThePathTheDirectoryListingAndTheRandomBytesAreCharged()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int directory = await init.OpenAsync("/", NinePConstants.OREAD);
        Preview1Host host = await Host(memory, new WasmLimits(long.MaxValue, 0), init);
        Write(memory, 0, "x"u8.ToArray());

        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int>)host.Function("path_unlink_file"))(directory, 0, 1));
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, long, int, int>)host.Function("fd_readdir"))(directory, 0, 1, 0, 0));
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int>)host.Function("random_get"))(0, 1));
    }

    [Fact]
    public async Task AVectorIsChargedItsWholeLengthNotItsLongestBuffer()
    {
        using var memory = new UnmanagedMemory(1, 1);
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int file = await init.CreateAsync("/tmp/meter", NinePConstants.ORDWR, 0b110_110_110);
        Preview1Host host = await Host(memory, new WasmLimits(long.MaxValue, 5), init);
        Write(memory, 1024, Vector((2048, 3), (4096, 5)));
        Write(memory, 2048, "abc"u8.ToArray());
        Write(memory, 4096, "defgh"u8.ToArray());

        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int, int>)host.Function("fd_write"))(file, 1024, 2, 8192));
        Assert.Throws<WasmLimitException>(() => ((Func<int, int, int, int, int>)host.Function("fd_read"))(file, 1024, 2, 8192));
    }

    private static async Task<Preview1Host> Host(UnmanagedMemory memory, WasmLimits limits)
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        return await Host(memory, limits, init);
    }

    private static async Task<Preview1Host> Host(UnmanagedMemory memory, WasmLimits limits, Process init)
    {
        var host = new Preview1Host(init, TimeProvider.System, limits);
        host.Attach(memory);
        await host.StartAsync([], []);
        return host;
    }

    private static byte[] Vector(params (uint Pointer, uint Length)[] buffers)
    {
        byte[] vector = new byte[buffers.Length * 8];
        for (int i = 0; i < buffers.Length; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(vector.AsSpan(i * 8), buffers[i].Pointer);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(vector.AsSpan((i * 8) + 4), buffers[i].Length);
        }

        return vector;
    }

    private static void Write(UnmanagedMemory memory, uint pointer, byte[] bytes)
        => new GuestMemory(memory).Write(pointer, bytes);
}
