using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NinePSharp.Fog.Auth.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Auth.Tests;

public sealed class SoftwareTpmTests
{
    // A port already taken makes swtpm fail at once; its own error, not a wait for a wrapper that
    // stays alive, is what the test sees.
    [Fact]
    [Trait("Category", "needs_swtpm")]
    public void ASwtpmThatCannotBindFailsAtOnceWithItsOwnError()
    {
        using var occupied = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        occupied.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)occupied.LocalEndPoint!).Port;

        var watch = Stopwatch.StartNew();
        var failure = Assert.Throws<InvalidOperationException>(() => SoftwareTpm.StartForTest(port, TimeSpan.FromSeconds(2)));

        Assert.Contains("address already in use", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"the start took {watch.Elapsed}");
    }
}
