namespace NinePSharp.Fog.Wasm;

internal static class WasmBinary
{
    // An unsigned LEB128 number at offset, which is left just past it.
    public static uint Leb128(byte[] image, ref int offset)
    {
        uint value = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = image[offset++];
            value += (uint)(b & 0x7f) << shift;
            if ((b & 0x80) == 0)
            {
                return value;
            }
        }
    }

    // The same, refusing a number that runs past the image or has too many bytes for a uint.
    public static bool TryLeb128(byte[] image, ref int offset, out uint value)
    {
        value = 0;
        for (int shift = 0; shift <= 28; shift += 7)
        {
            if (offset < 0 || offset >= image.Length)
            {
                return false;
            }

            byte b = image[offset++];
            value += (uint)(b & 0x7f) << shift;
            if ((b & 0x80) == 0)
            {
                return true;
            }
        }

        return false;
    }
}
