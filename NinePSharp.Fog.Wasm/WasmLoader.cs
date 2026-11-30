using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Wasm;

// exec's loader for WASM: the eight-byte preamble tells a core module from a component, and a file
// that begins with the magic and is neither is refused as an invalid executable. The component form
// is refused until the component layer lands in a later slice. The clock is the applications' time.
public sealed class WasmLoader(TimeProvider clock)
{
    // The largest image exec reads.
    public const int ImageLimit = 64 << 20;

    public async ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header)
    {
        WasmPreamble.Form form = WasmPreamble.Classify(header.Span);
        if (form == WasmPreamble.Form.None)
        {
            return null;
        }

        if (form == WasmPreamble.Form.CoreModule)
        {
            return Preview1Module.Load(await process.ReadImageAsync(path, ImageLimit), process, clock).RunAsync;
        }

        // A component is a valid exec format, but the component layer has not landed yet.
        throw new SyscallException(Errors.BadExec);
    }
}
