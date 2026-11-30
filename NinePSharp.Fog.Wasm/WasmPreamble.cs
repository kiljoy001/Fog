namespace NinePSharp.Fog.Wasm;

// The eight bytes that tell the exec formats apart: the WASM magic, then a core module's version
// or a component's version and layer. A file without the magic is not WASM; one that begins with it
// and is neither preamble is refused as an invalid executable.
internal static class WasmPreamble
{
    public const int Length = 8;

    private static readonly byte[] Magic = [0x00, 0x61, 0x73, 0x6d];
    private static readonly byte[] CoreModule = [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00];
    private static readonly byte[] Component = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];

    public enum Form
    {
        None,
        CoreModule,
        Component,
        Invalid,
    }

    public static Form Classify(ReadOnlySpan<byte> header)
    {
        if (!header.StartsWith(Magic))
        {
            return Form.None;
        }

        if (header.Length < Length)
        {
            return Form.Invalid;
        }

        return header[..Length].SequenceEqual(CoreModule) ? Form.CoreModule
            : header[..Length].SequenceEqual(Component) ? Form.Component
            : Form.Invalid;
    }
}
