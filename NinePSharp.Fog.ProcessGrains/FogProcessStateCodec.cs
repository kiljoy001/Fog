namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The explicit, versioned encoding of a process grain's durable state.</summary>
public static class FogProcessStateCodec
{
    /// <summary>Encodes the state.</summary>
    public static byte[] Encode(FogProcessState state)
        => throw new NotImplementedException();

    /// <summary>
    /// Decodes the state, or refuses it with <see cref="FogProcessStateFormatException"/> for a
    /// truncated, oversized, or unsupported encoding.
    /// </summary>
    public static FogProcessState Decode(ReadOnlySpan<byte> encoded)
        => throw new NotImplementedException();
}
