using NinePSharp.Fog.ProcessGrains;

namespace NinePSharp.Fuzzer;

// A serialized process state, decoded as the process grain's codec decodes it: it is a state or
// refused with the codec's format error, and fails no other way. Nothing decoded is run.
public static class FogProcessStateFuzz
{
    private const int Limit = 1 << 20;

    public static void Run(Stream input)
    {
        byte[] buffer = new byte[Limit];
        int length = input.ReadAtLeast(buffer, buffer.Length, false);
        try
        {
            FogProcessStateCodec.Decode(buffer.AsSpan(0, length));
        }
        catch (FogProcessStateFormatException)
        {
        }
    }
}
