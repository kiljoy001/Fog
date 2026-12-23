using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using WebAssembly;
using WebAssembly.Runtime;

namespace NinePSharp.Fog.Wasm;

// A core module admitted to run under WASI Preview 1. Admission checks what the engine would allow:
// a start section, which would run before the host holds the memory, and the one memory the module
// defines, which must be 32-bit and not shared, with whatever maximum it declares or none;
// dotnet-webassembly ignores the shared flag, so it is read from the binary. The rest holds because
// the module is set up when exec loads it: imports are bound only as Preview 1's functions with
// their WITX types, so any other import fails to bind; the exports must hold a memory named "memory"
// and a _start: () -> (). A module that cannot be set up is refused before exec commits; one loaded
// and never run is left to the collector, which frees its memory.
internal sealed class Preview1Module
{
    private const byte MemorySection = 5;
    private const byte TypeSection = 1;
    private const byte CodeSection = 10;
    private const uint Shared = 2;
    private readonly Preview1Host host;
    private readonly Instance<object> instance;
    private readonly Action start;

    private Preview1Module(Preview1Host host, Instance<object> instance, Action start)
    {
        this.host = host;
        this.instance = instance;
        this.start = start;
    }

    public static Preview1Module Load(byte[] image, Process process, TimeProvider clock, WasmLimits? limits = null)
        => Load(image, process, clock, Module.ReadFromBinary, limits);

    public async Task RunAsync(Process process, IReadOnlyList<string> argv)
    {
        using (instance)
        {
            await host.StartAsync(argv, await EnvironmentAsync(process));
            process.Exits(await Guest.RunAsync(start));
        }
    }

    internal static Preview1Module Load(byte[] image, Process process, TimeProvider clock, Func<Stream, Module> read, WasmLimits? limits = null)
        => TryLoad(image, process, clock, read, limits ?? WasmLimits.Unlimited) ?? throw new SyscallException(Errors.BadExec);

    // The flags of the one memory the module defines; admission has already found it. A section
    // length that runs past the image, or a LEB128 that does not end, refuses the image rather than
    // walking off the end or around it.
    internal static bool SharesMemory(byte[] image)
    {
        int offset = 8;
        while (offset < image.Length)
        {
            byte id = image[offset++];
            if (!WasmBinary.TryLeb128(image, ref offset, out uint size) || size > (uint)(image.Length - offset))
            {
                return false;
            }

            int end = offset + (int)size;
            if (id == MemorySection)
            {
                if (!WasmBinary.TryLeb128(image, ref offset, out _)
                    || !WasmBinary.TryLeb128(image, ref offset, out uint flags))
                {
                    return false;
                }

                return (flags & Shared) != 0;
            }

            offset = end;
        }

        return false;
    }

    // The sections' lengths fit the image, and the type section's vectors are no longer than the
    // bytes that hold them. The library parses those vectors later; this refuses an overlong count
    // before it can walk it.
    internal static bool Plausible(byte[] image)
    {
        int offset = 8;
        while (offset < image.Length)
        {
            byte id = image[offset++];
            if (!WasmBinary.TryLeb128(image, ref offset, out uint size) || size > (uint)(image.Length - offset))
            {
                return false;
            }

            int end = offset + (int)size;
            if ((id == TypeSection && !ValidTypes(image, offset, end))
                || (id == CodeSection && !ValidCode(image, offset, end)))
            {
                return false;
            }

            offset = end;
        }

        return true;
    }

    internal static bool ValidTypes(byte[] image, int start, int end)
    {
        int at = start;

        // Stryker disable once Arithmetic : a count over the bytes left cannot fit its types either way
        bool fits = WasmBinary.TryLeb128(image, ref at, out uint count) && count <= (uint)(end - at);

        if (!fits)
        {
            return false;
        }

        for (uint i = 0; i < count; i++)
        {
            int before = at;

            // Stryker disable once Equality : at is never past end here, and at the end there is no type to read
            if (before >= end || image[at++] != 0x60)
            {
                return false;
            }

            if (!ValidVector(image, ref at, end) || !ValidVector(image, ref at, end))
            {
                return false;
            }
        }

        return at == end;
    }

    internal static bool ValidCode(byte[] image, int start, int end)
    {
        int at = start;

        // Stryker disable once Arithmetic : a count over the bytes left cannot fit its entries either way
        bool fits = WasmBinary.TryLeb128(image, ref at, out uint count) && count <= (uint)(end - at);

        if (!fits)
        {
            return false;
        }

        for (uint i = 0; i < count; i++)
        {
            if (!WasmBinary.TryLeb128(image, ref at, out uint size))
            {
                return false;
            }

            // Stryker disable once Arithmetic : an entry over the bytes left cannot fit its body either way
            if (size > (uint)(end - at))
            {
                return false;
            }

            int bodyEnd = at + (int)size;
            if (!WasmBinary.TryLeb128(image, ref at, out uint locals))
            {
                return false;
            }

            if (locals > (uint)(bodyEnd - at))
            {
                return false;
            }

            at = bodyEnd;
        }

        return at == end;
    }

    internal static bool ValidVector(byte[] image, ref int at, int end)
    {
        bool read = WasmBinary.TryLeb128(image, ref at, out uint count);

        // Stryker disable once Arithmetic : a count over the bytes left cannot fit its elements either way
        if (!read || count > (uint)(end - at))
        {
            return false;
        }

        at += (int)count;
        return true;
    }

    private static Preview1Module? TryLoad(byte[] image, Process process, TimeProvider clock, Func<Stream, Module> read, WasmLimits limits)
    {
        try
        {
            if (!Plausible(image))
            {
                return null;
            }

            Module module = read(new MemoryStream(image));
            if (Admissible(module) && !SharesMemory(image))
            {
                return Instantiate(module, image, process, clock, limits);
            }
        }
        catch (Exception)
        {
            // However an untrusted image fails to be read, compiled or set up, it is not a program.
        }

        return null;
    }

    private static bool Admissible(Module module)
        => module.Start is null && module.Memories is [{ ResizableLimits.Is64Bit: false }];

    private static Preview1Module Instantiate(Module module, byte[] image, Process process, TimeProvider clock, WasmLimits limits)
    {
        var host = new Preview1Host(process, clock, limits);
        var imports = new ImportDictionary();
        foreach (string name in module.Imports.OfType<Import.Function>().Select(function => function.Field).Distinct())
        {
            imports.Add(Preview1.Module, name, new FunctionImport(host.Function(name)));
        }

        Instance<object> instance = Compile.FromBinary<object>(new MemoryStream(image))(imports);
        object exports = instance.Exports;
        host.Attach((UnmanagedMemory)exports.GetType().GetProperty("memory")!.GetValue(exports)!);
        return new Preview1Module(host, instance, (Action)Delegate.CreateDelegate(typeof(Action), exports, "_start"));
    }

    // Preview 1's environment is fixed when the module starts: the process's /env as it is then.
    private static async Task<IReadOnlyList<string>> EnvironmentAsync(Process process)
    {
        int directory = await process.OpenAsync("/env", NinePConstants.OREAD);
        var environment = new List<string>();
        foreach (Stat entry in await process.DirReadAsync(directory))
        {
            int fd = await process.OpenAsync($"/env/{entry.Name}", NinePConstants.OREAD);
            environment.Add($"{entry.Name}={Encoding.UTF8.GetString((await process.ReadAsync(fd, (int)entry.Length)).Span)}");
            await process.CloseAsync(fd);
        }

        await process.CloseAsync(directory);
        return environment;
    }
}
