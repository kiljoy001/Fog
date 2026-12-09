using System.Diagnostics;

namespace NinePSharp.Fog.Server.Tests;

// The openssl binary the control listener's session test runs as a TLS client: FOG_OPENSSL, or
// openssl on the path. A machine without one leaves that test out of the gate; asking for it
// fails rather than skipping.
internal static class OpenSsl
{
    internal static string Binary
        => Environment.GetEnvironmentVariable("FOG_OPENSSL") is { Length: > 0 } binary ? binary : "openssl";

    internal static bool Configured
        => Environment.GetEnvironmentVariable("FOG_OPENSSL") is { Length: > 0 }
            || (Environment.GetEnvironmentVariable("PATH") is { } path
                && path.Split(':').Any(directory => File.Exists(Path.Combine(directory, "openssl"))));

    // Why openssl cannot be run, or null when it can.
    internal static string? Unavailable
        => Configured ? null : "no openssl on the path: set FOG_OPENSSL or put openssl on the path";

    internal static Process Start(params string[] arguments)
    {
        if (Unavailable is string reason)
        {
            throw new InvalidOperationException(reason);
        }

        var start = new ProcessStartInfo(Binary) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("openssl did not start");
    }
}
