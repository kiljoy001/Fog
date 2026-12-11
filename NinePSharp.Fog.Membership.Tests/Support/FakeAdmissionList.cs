using System.Security.Cryptography;
using System.Text;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>The fake chain admission set and address-to-DID index.</summary>
internal sealed class FakeAdmissionList : IAdmissionList
{
    private readonly Dictionary<string, string> dids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Node, string? Boot)> bindings = new(StringComparer.Ordinal);
    private readonly HashSet<string> admitted = new(StringComparer.Ordinal);

    public string? Resolve(SiloAddress address) => dids.GetValueOrDefault(Key(address));

    public bool IsAdmitted(string did) => admitted.Contains(did);

    public string? Node(SiloAddress address) => bindings.TryGetValue(Key(address), out var binding) ? binding.Node : null;

    public string? NodeBoot(SiloAddress address) => bindings.TryGetValue(Key(address), out var binding) ? binding.Boot : null;

    internal FakeAdmissionList Enroll(SiloAddress address, string did, string? node = null, string? boot = null)
    {
        string key = Key(address);
        dids[key] = did;
        bindings[key] = (node ?? "node-" + address.Endpoint.Port, boot ?? Boot(address));
        return this;
    }

    internal FakeAdmissionList Admit(SiloAddress address, string did, string? node = null, string? boot = null)
    {
        Enroll(address, did, node, boot);
        admitted.Add(did);
        return this;
    }

    internal FakeAdmissionList AdmitWithNodeOnly(SiloAddress address, string did)
    {
        string key = Key(address);
        dids[key] = did;
        bindings[key] = ("node-" + address.Endpoint.Port, null);
        admitted.Add(did);
        return this;
    }

    internal FakeAdmissionList BindOnly(SiloAddress address, string node, string boot)
    {
        bindings[Key(address)] = (node, boot);
        return this;
    }

    internal FakeAdmissionList Revoke(string did)
    {
        admitted.Remove(did);
        return this;
    }

    private static string Key(SiloAddress address) =>
        address.Endpoint.Address + ":" +
        address.Endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
        address.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Boot(SiloAddress address) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Key(address))));
}
