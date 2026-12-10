using System.Net;
using System.Net.Sockets;
using NinePSharp.Fog.Kernel;

namespace FogV64Host;

/// <summary>The browser has no host interfaces; the kernel keeps its loopback and devices.</summary>
public sealed class BrowserHostNetwork : HostNetwork
{
    public override IReadOnlyList<HostInterface> Interfaces() => [];

    public override Task<IPAddress[]> ResolveAsync(string name, AddressFamily family) =>
        Task.FromResult(Array.Empty<IPAddress>());

    public override Task<string> ReverseAsync(IPAddress address) => Task.FromResult(string.Empty);
}
