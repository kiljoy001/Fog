using Orleans.Runtime;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>The fake chain admission set and address-to-DID index.</summary>
internal sealed class FakeAdmissionList : IAdmissionList
{
    private readonly Dictionary<string, string> dids = new(StringComparer.Ordinal);
    private readonly HashSet<string> admitted = new(StringComparer.Ordinal);

    public string? Resolve(SiloAddress address) => dids.GetValueOrDefault(Key(address));

    public bool IsAdmitted(string did) => admitted.Contains(did);

    internal FakeAdmissionList Enroll(SiloAddress address, string did)
    {
        dids[Key(address)] = did;
        return this;
    }

    internal FakeAdmissionList Admit(SiloAddress address, string did)
    {
        Enroll(address, did);
        admitted.Add(did);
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
}
