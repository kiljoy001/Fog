namespace NinePSharp.Fog.ProcessGrains;

/// <summary>A process state that the codec refuses.</summary>
public sealed class FogProcessStateFormatException : Exception
{
    /// <summary>Creates the refusal with its reason.</summary>
    public FogProcessStateFormatException(string message)
        : base(message)
    {
    }
}
