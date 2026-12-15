using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Wasm;

// exec's loader for WASM: the eight-byte preamble tells a core module from a component, and a file
// that begins with the magic and is neither is refused as an invalid executable. The component form
// is refused until the component layer lands in a later slice. The clock is the applications' time.
public sealed class WasmLoader(TimeProvider clock, WasmLimits? limits = null, string? helperPath = null, string? owner = null)
{
    // The largest image exec reads.
    public const int ImageLimit = 64 << 20;

    private readonly WasmAdmission? admission = limits is { } allowed && allowed.ConcurrentProcesses > 0 ? new WasmAdmission(allowed.ConcurrentProcesses) : null;
    private readonly string helperOwner = owner ?? "local";

    /// <summary>
    /// Loads a WASM image for exec. Cancellation is the host's note to the process: a helper is
    /// reaped by the process reaper, and the Preview 1 runner has no point at which to notice it.
    /// </summary>
    public async ValueTask<ProgramMain?> LoadAsync(
        Process process,
        string path,
        ReadOnlyMemory<byte> header,
        CancellationToken cancellationToken)
    {
        WasmPreamble.Form form = WasmPreamble.Classify(header.Span);
        if (form == WasmPreamble.Form.None)
        {
            return null;
        }

        if (form == WasmPreamble.Form.CoreModule)
        {
            byte[] image = await process.ReadImageAsync(path, ImageLimit);
            ProgramMain main = helperPath is not null
                ? async (guest, argv) => guest.Exits(await WasmHelper.RunAsync(guest, image, argv, helperPath, helperOwner, limits, cancellationToken))
                : Preview1Module.Load(image, process, clock, limits).RunAsync;
            return admission is null ? main : async (guest, argv) =>
            {
                using (await admission.EnterAsync())
                {
                    await main(guest, argv);
                }
            };
        }

        // A component preamble belongs to the component parser, which owns its own refusal text
        // even before the layer can instantiate and run it.
        if (form == WasmPreamble.Form.Component)
        {
            byte[] component = await process.ReadImageAsync(path, ImageLimit);
            try
            {
                ComponentImage image = ComponentBinary.Read(component);
                ComponentProfile.Validate(image);
                if (helperPath is not null && image.CoreModules.Count > 0)
                {
                    return async (guest, argv) => guest.Exits(await WasmHelper.RunAsync(guest, image.CoreModules[0], argv, helperPath, helperOwner, limits, cancellationToken));
                }

                return ComponentModule.Load(component).RunAsync;
            }
            catch (ComponentException)
            {
                throw new SyscallException(ComponentBinary.Invalid);
            }
        }

        // Stryker disable once Statement : WasmPreamble.Classify returns None, CoreModule, or Component; None returns null at the top, the Core and Component branches return, so this final throw is unreachable
        throw new SyscallException(Errors.BadExec);
    }

    public ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header)
        => LoadAsync(process, path, header, CancellationToken.None);
}
