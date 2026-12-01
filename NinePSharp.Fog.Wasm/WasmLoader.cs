using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Wasm;

// exec's loader for WASM: the eight-byte preamble tells a core module from a component, and a file
// that begins with the magic and is neither is refused as an invalid executable. The component form
// is refused until the component layer lands in a later slice. The clock is the applications' time.
public sealed class WasmLoader(TimeProvider clock, WasmLimits? limits = null, string? helperPath = null)
{
    // The largest image exec reads.
    public const int ImageLimit = 64 << 20;

    private readonly WasmAdmission? admission = limits is { ConcurrentProcesses: > 0 } allowed ? new WasmAdmission(allowed.ConcurrentProcesses) : null;

    public async ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header)
    {
        WasmPreamble.Form form = WasmPreamble.Classify(header.Span);
        if (form == WasmPreamble.Form.None)
        {
            return null;
        }

        if (form == WasmPreamble.Form.CoreModule)
        {
            byte[] image = await process.ReadImageAsync(path, ImageLimit);
            if (helperPath is not null)
            {
                return async (guest, argv) => guest.Exits(await WasmHelper.RunAsync(guest, image, argv, helperPath));
            }

            ProgramMain main = Preview1Module.Load(image, process, clock, limits).RunAsync;
            return admission is null ? main : async (guest, argv) =>
            {
                using (await admission.EnterAsync())
                {
                    await main(guest, argv);
                }
            };
        }

        // A component is a valid exec format, but the component layer has not landed yet.
        throw new SyscallException(Errors.BadExec);
    }
}
