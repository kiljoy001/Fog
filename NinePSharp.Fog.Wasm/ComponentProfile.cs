using System.Globalization;
using WebAssembly;

namespace NinePSharp.Fog.Wasm;

// The WASI 0.2 component profile: only the ungated interfaces at 0.2.0 through 0.2.12, no
// component start section, and a run export. The type checker is still C1's job; this is the
// allowlist and the core-module admission every component must pass first.
internal static class ComponentProfile
{
    private static readonly string[] Allowed =
    [
        "wasi:io/", "wasi:clocks/", "wasi:random/", "wasi:filesystem/",
        "wasi:sockets/", "wasi:cli/",
    ];

    private static readonly string[] Forbidden =
    [
        "wasi:http/", "wasi:clocks/timezone@",
    ];

    private static readonly string[] Gated =
    [
        "async", "stream", "future", "map", "error-context",
    ];

    public static void Validate(ComponentImage image)
    {
        if (image.Sections.Any(section => section.Id == 9))
        {
            throw new ComponentException();
        }

        bool run = false;
        foreach (string name in image.Names)
        {
            if (Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                throw new ComponentException();
            }

            if (name.StartsWith("wasi:", StringComparison.Ordinal))
            {
                if (!Allowed.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    throw new ComponentException();
                }

                if (Gated.Any(word => name.Contains(word, StringComparison.Ordinal)))
                {
                    throw new ComponentException();
                }

                CheckVersion(name);
                run |= name.StartsWith("wasi:cli/run", StringComparison.Ordinal);
            }
            else if (name.Contains(':', StringComparison.Ordinal))
            {
                throw new ComponentException();
            }
        }

        if (!run)
        {
            throw new ComponentException();
        }

        foreach (byte[] core in image.CoreModules)
        {
            CheckCore(core);
        }
    }

    private static void CheckVersion(string name)
    {
        int at = name.IndexOf("@0.", StringComparison.Ordinal);

        // Stryker disable once Equality : a wasi interface name cannot start with the version marker, so at is -1 or past zero
        if (at < 0)
        {
            return;
        }

        // Stryker disable once Arithmetic : one character earlier only changes the first part, never the minor or patch
        string[] parts = name[(at + 1)..].Split('.');
        if (parts.Length < 3
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2].Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            throw new ComponentException();
        }

        if (minor > 2 || (minor == 2 && patch > 12) || minor == 3)
        {
            throw new ComponentException();
        }
    }

    private static void CheckCore(byte[] image)
    {
        try
        {
            Module module = Module.ReadFromBinary(new MemoryStream(image));
            if (module.Start is not null
                || module.Memories is not [{ ResizableLimits.Is64Bit: false }]
                || module.Imports.OfType<Import.Function>().Any(function => function.Module == Preview1.Module))
            {
                throw new ComponentException();
            }
        }
        catch (Exception error) when (error is not ComponentException)
        {
            throw new ComponentException();
        }
    }
}
