using System.Globalization;
using System.Net;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The admission set of a cluster set up by hand: the silo endpoints its operator lists, each
/// bound to its node and node boot. A silo is admitted by its endpoint whatever its generation,
/// so a restarted silo joins again as itself; an endpoint not listed may neither join nor be
/// reported. Its identity is <c>fog:</c> and its node's name.
/// </summary>
public sealed class FogConfiguredAdmissionList : IAdmissionList
{
    private const string Prefix = "fog:";
    private readonly Dictionary<string, FogAdmittedSilo> silos = new(StringComparer.Ordinal);
    private readonly HashSet<string> nodes = new(StringComparer.Ordinal);

    public FogConfiguredAdmissionList(IEnumerable<FogAdmittedSilo> admitted)
    {
        ArgumentNullException.ThrowIfNull(admitted);
        foreach (FogAdmittedSilo silo in admitted)
        {
            ArgumentNullException.ThrowIfNull(silo);
            ArgumentNullException.ThrowIfNull(silo.Endpoint);
            if (!PlainName(silo.Node) || !Boot(silo.NodeBoot) || !silos.TryAdd(Key(silo.Endpoint), silo))
            {
                throw new ArgumentException("Each admitted silo needs an endpoint of its own, a plain node name and a 64-hex boot.", nameof(admitted));
            }

            nodes.Add(silo.Node);
        }
    }

    public string? Resolve(SiloAddress address) => Find(address) is { } silo ? Prefix + silo.Node : null;

    public bool IsAdmitted(string did) =>
        did is not null && did.StartsWith(Prefix, StringComparison.Ordinal) && nodes.Contains(did[Prefix.Length..]);

    public string? Node(SiloAddress address) => Find(address)?.Node;

    public string? NodeBoot(SiloAddress address) => Find(address)?.NodeBoot;

    private static string Key(IPEndPoint endpoint) =>
        endpoint.Address + ":" + endpoint.Port.ToString(CultureInfo.InvariantCulture);

    private static bool PlainName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 64 &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static bool Boot(string? boot) =>
        boot is { Length: 64 } && boot.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private FogAdmittedSilo? Find(SiloAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return silos.GetValueOrDefault(Key(address.Endpoint));
    }
}
