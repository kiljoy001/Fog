using System.Diagnostics;

namespace NinePSharp.Fog.Rc.Tests.Support;

// The drawterm binary the terminal scenarios run: FOG_DRAWTERM, or drawterm on the path. A machine
// without one leaves those scenarios out of the gate; asking for one fails rather than skipping.
internal static class Drawterm
{
    internal static string Binary
        => Environment.GetEnvironmentVariable("FOG_DRAWTERM") is { Length: > 0 } binary ? binary : "drawterm";

    internal static bool Configured
        => Environment.GetEnvironmentVariable("FOG_DRAWTERM") is { Length: > 0 }
            || (Environment.GetEnvironmentVariable("PATH") is { } path
                && path.Split(':').Any(directory => File.Exists(Path.Combine(directory, "drawterm"))));

    // Why drawterm cannot be run, or null when it can.
    internal static string? Unavailable
        => Configured ? null : $"no drawterm on the path: set FOG_DRAWTERM or put drawterm on the path";

    // The process of drawterm, started with the arguments given and, when one is named, an empty
    // namespace directory so that it finds no plan9port factotum of the machine's.
    internal static Process Start(string? namespaceDirectory, params string[] arguments)
    {
        if (Unavailable is string reason)
        {
            throw new InvalidOperationException(reason);
        }

        var start = new ProcessStartInfo(Binary) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (namespaceDirectory is not null)
        {
            start.Environment["NAMESPACE"] = namespaceDirectory;
        }

        return Process.Start(start) ?? throw new InvalidOperationException("drawterm did not start");
    }
}
