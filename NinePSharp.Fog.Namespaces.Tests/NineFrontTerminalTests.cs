using NinePSharp.Fog.Namespaces.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Namespaces.Tests;

// Whether a machine has a 9front to ask: the @needs_9front scenarios need one and fail without it,
// while the rc oracle makes its extra comparison only when one is configured.
public sealed class NineFrontTerminalTests
{
    [Fact]
    public void WithNoIsoAndNoDefaultItIsNotConfigured()
    {
        using var environment = new HomeEnvironment(home: EmptyHome(), iso: null);
        Assert.False(NineFrontTerminal.Configured);
    }

    // An explicit FOG_9FRONT_ISO is the machine saying it has a 9front: if the file is not there,
    // the terminal is unavailable and asking for it fails rather than leaving the comparison out.
    [Fact]
    public void WithFogIsoSetItIsConfiguredEvenWhenTheFileIsMissing()
    {
        string home = EmptyHome();
        string iso = Path.Combine(home, "missing.iso");
        using var environment = new HomeEnvironment(home, iso);
        Assert.True(NineFrontTerminal.Configured);
        string? unavailable = NineFrontTerminal.Unavailable;
        Assert.NotNull(unavailable);
        Assert.Contains(iso, unavailable, StringComparison.Ordinal);
    }

    private static string EmptyHome() => Directory.CreateTempSubdirectory("fog-home-").FullName;

    // HOME and FOG_9FRONT_ISO for a test, kept as they were before it and put back after.
    private sealed class HomeEnvironment : IDisposable
    {
        private readonly string? home = Environment.GetEnvironmentVariable("HOME");
        private readonly string? iso = Environment.GetEnvironmentVariable("FOG_9FRONT_ISO");
        private readonly string directory;

        internal HomeEnvironment(string home, string? iso)
        {
            directory = home;
            Environment.SetEnvironmentVariable("HOME", home);
            Environment.SetEnvironmentVariable("FOG_9FRONT_ISO", iso);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("HOME", home);
            Environment.SetEnvironmentVariable("FOG_9FRONT_ISO", iso);
            Directory.Delete(directory, recursive: true);
        }
    }
}
