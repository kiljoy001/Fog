using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Wasm;

// The first canonical ABI slice: primitive integers and byte strings. Guest-memory pointers,
// realloc, lists and records follow in the interface slices; these rules are shared by every
// lifted and lowered value.
internal static class CanonicalAbi
{
    public const int MaxStringBytes = 1 << 20;
    public const int MaxListBytes = 1 << 20;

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

    public static byte[] LowerList(ReadOnlySpan<byte> bytes)
        => bytes.Length <= MaxListBytes ? bytes.ToArray() : throw new FormatException("list too long");

    public static byte[] LiftList(ReadOnlySpan<byte> bytes)
        => bytes.Length <= MaxListBytes ? bytes.ToArray() : throw new FormatException("list too long");

    // result<_, stream-error>: a one-byte discriminant and a one-byte stream-error enum.
    public static byte[] LowerStreamResult(bool ok, byte error)
        => ok ? [0, 0] : error is 0 or 1 ? [1, error] : throw new FormatException("bad stream-error");

    public static (bool Ok, byte Error) LiftStreamResult(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 2)
        {
            throw new FormatException("stream result needs two bytes");
        }

        return bytes[0] switch
        {
            0 when bytes[1] == 0 => (true, 0),
            0 => throw new FormatException("ok stream result carries an error"),
            1 when bytes[1] is 0 or 1 => (false, bytes[1]),
            _ => throw new FormatException("bad stream result discriminant"),
        };
    }

    // result<_, u32> as the canonical ABI lays it out: a little-endian discriminant followed by
    // the error payload; an ok result leaves the payload zero.
    public static byte[] LowerResult(bool ok, uint code)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, ok ? 0 : 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), ok ? 0 : code);
        return bytes;
    }

    public static (bool Ok, uint Code) LiftResult(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 8)
        {
            throw new FormatException("result needs eight bytes");
        }

        int discriminant = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        uint code = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        return discriminant switch
        {
            0 when code == 0 => (true, 0),
            0 => throw new FormatException("ok result carries a payload"),
            1 => (false, code),
            _ => throw new FormatException("bad result discriminant"),
        };
    }
}
