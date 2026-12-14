using System.Buffers.Binary;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>The loader's admission and component admission paths.</summary>
public sealed class WasmLoaderTests
{
    [Fact]
    public void ANegativeAdmissionLimitIsNoAdmission()
    {
        _ = new WasmLoader(TimeProvider.System, new WasmLimits(ConcurrentProcesses: -1));
    }

    [Fact]
    public async Task AComponentWithAnUnlistedImportIsRefusedByTheLoader()
    {
        byte[] image = Component(
            Strings("wasi:http/outgoing-handler@0.2.12"),
            Strings("wasi:cli/run@0.2.12"),
            Fixture("component-core"));
        var loader = new WasmLoader(TimeProvider.System);
        var (_, init) = await BootAsync(loader);
        await WriteAsync(init, image);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => loader.LoadAsync(init, "/bin/app", image.AsMemory(0, 8), CancellationToken.None).AsTask());

        Assert.Equal(ComponentBinary.Invalid, error.Message);
    }

    [Fact]
    public async Task AComponentWithAnUnlistedImportIsRefusedBeforeTheHelperPath()
    {
        byte[] image = Component(
            Strings("wasi:http/outgoing-handler@0.2.12"),
            Strings("wasi:cli/run@0.2.12"),
            Fixture("component-core"));
        var loader = new WasmLoader(
            TimeProvider.System,
            helperPath: Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll"));
        var (_, init) = await BootAsync(loader);
        await WriteAsync(init, image);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => loader.LoadAsync(init, "/bin/app", image.AsMemory(0, 8), CancellationToken.None).AsTask());

        Assert.Equal(ComponentBinary.Invalid, error.Message);
    }

    [Fact]
    public async Task AComponentWithoutCoreModulesDoesNotTakeTheHelperPath()
    {
        byte[] image = Component(
            Strings("wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12"));
        var loader = new WasmLoader(
            TimeProvider.System,
            helperPath: Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll"));
        var (_, init) = await BootAsync(loader);
        await WriteAsync(init, image);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(
            () => loader.LoadAsync(init, "/bin/app", image.AsMemory(0, 8), CancellationToken.None).AsTask());

        Assert.Equal("component header invalid", error.Message);
    }

    private static async Task<(FogKernel Kernel, Process Init)> BootAsync(WasmLoader loader)
    {
        var store = new RamFs("ram", "#R", "none", clock: TimeProvider.System);
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), store, store.Root, "none", loader.LoadAsync);
        Process init = await kernel.BootAsync();
        return (kernel, init);
    }

    private static async Task WriteAsync(Process init, byte[] image)
    {
        int fd = await init.CreateAsync("/bin/app", NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, image);
        await init.CloseAsync(fd);
    }

    private static byte[] Component(byte[] imports, byte[] exports)
        => [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(10, imports), .. Section(11, exports)];

    private static byte[] Component(byte[] imports, byte[] exports, byte[] core)
        => [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(1, core), .. Section(10, imports), .. Section(11, exports)];

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".wasm"));

    private static byte[] Section(byte id, byte[] payload)
    {
        var section = new MemoryStream();
        section.WriteByte(id);
        WriteLeb(section, (uint)payload.Length);
        section.Write(payload);
        return section.ToArray();
    }

    private static void WriteLeb(Stream stream, uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }

    private static byte[] Strings(params string[] values)
    {
        var data = new MemoryStream();
        foreach (string value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)bytes.Length);
            data.Write(length);
            data.Write(bytes);
        }

        return data.ToArray();
    }
}
