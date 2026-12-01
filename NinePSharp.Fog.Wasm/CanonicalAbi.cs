using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Wasm;

// The first canonical ABI slice: primitive integers and byte strings. Guest-memory pointers,
// realloc, lists and records follow in the interface slices; these rules are shared by every
// lifted and lowered value.
internal static class CanonicalAbi
{
    public const int MaxStringBytes = 1 << 20;

    private static readonly Encoding Utf8 = Encoding.GetEncoding(
        "utf-8",
        EncoderFallback.ExceptionFallback,
        DecoderFallback.ExceptionFallback);

    public static byte[] LowerI32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    public static int LiftI32(ReadOnlySpan<byte> bytes)
        => bytes.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : throw new FormatException("i32 needs four bytes");

    public static byte[] LowerString(string value)
    {
        byte[] bytes = Utf8.GetBytes(value);
        return bytes.Length <= MaxStringBytes ? bytes : throw new FormatException("string too long");
    }

    public static string LiftString(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxStringBytes)
        {
            throw new FormatException("string too long");
        }

        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException error)
        {
            throw new FormatException(error.Message, error);
        }
    }
}
