using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Wasm;

// The component preamble and section framing. The component layer owns the rest: until C2/C4
// instantiate and link a component, a component that reaches this parser is refused, but with the
// component's own error rather than a core module's.
internal static class ComponentBinary
{
    public const string Invalid = "component header invalid";

    private static readonly byte[] Preamble = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];

    public static void Validate(byte[] image)
    {
        if (image.Length < Preamble.Length || !image.AsSpan(0, Preamble.Length).SequenceEqual(Preamble))
        {
            throw new ComponentException();
        }

        int at = Preamble.Length;
        bool export = false;
        while (at < image.Length)
        {
            byte id = image[at++];
            uint size = WasmBinary.Leb128(image, ref at);
            if (id > 11 || size > (uint)(image.Length - at))
            {
                throw new ComponentException();
            }

            if (id == 9)
            {
                // A component start function runs before the bridge owns the instance.
                throw new ComponentException();
            }

            export |= id == 11;
            at += (int)size;
        }

        if (!export)
        {
            throw new ComponentException();
        }

        // The section bytes still need the component type checker; no component is admitted until
        // C1's type/import/export validation lands.
        throw new ComponentException();
    }

    // A component's section names are UTF-8 in its type section; this is the one text check the
    // refusal path can make before the full validator exists.
    public static bool NamesGatedFeature(ReadOnlySpan<byte> section)
    {
        string text = Encoding.UTF8.GetString(section);
        return text.Contains("async", StringComparison.Ordinal)
            || text.Contains("stream", StringComparison.Ordinal)
            || text.Contains("future", StringComparison.Ordinal)
            || text.Contains("error-context", StringComparison.Ordinal);
    }

    public static uint ReadSize(byte[] image, ref int at) => WasmBinary.Leb128(image, ref at);

    public static uint ReadUInt32(byte[] image, ref int at)
    {
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at));
        at += 4;
        return value;
    }
}
