namespace NinePSharp.Fog.Wasm;

// The component preamble and section framing. The component layer owns the rest: once the image
// passes the profile, C2 links its core modules and C4 calls its run export.
internal static class ComponentBinary
{
    public const string Invalid = "component header invalid";

    private static readonly byte[] Preamble = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];

    public static ComponentImage Read(byte[] image)
    {
        if (image.Length < Preamble.Length || !image.AsSpan(0, Preamble.Length).SequenceEqual(Preamble))
        {
            throw new ComponentException();
        }

        var sections = new List<ComponentSection>();
        var cores = new List<byte[]>();
        int at = Preamble.Length;
        while (at < image.Length)
        {
            // Stryker disable once Update : decrementing at after reading id makes Leb128 consume the byte before it and return to the same id, so Read never advances and the mutant only times out
            byte id = image[at++];
            uint size = WasmBinary.Leb128(image, ref at);
            if (id > 11 || size > (uint)(image.Length - at))
            {
                throw new ComponentException();
            }

            byte[] payload = image.AsSpan(at, (int)size).ToArray();
            sections.Add(new ComponentSection(id, payload));
            if (id == 1)
            {
                cores.Add(payload);
            }

            at += (int)size;
        }

        return new ComponentImage(sections, cores);
    }

    public static void Validate(byte[] image) => ComponentProfile.Validate(Read(image));
}
