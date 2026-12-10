using NinePSharp.Fog.Kernel;

namespace FogV64Host;

/// <summary>The page has no terminal stdin; #c/cons is not used by the 9P tree.</summary>
public sealed class BrowserHostConsole : HostConsole
{
    public BrowserHostConsole()
        : base(() => TextReader.Null, () => false, () => default)
    {
    }
}
