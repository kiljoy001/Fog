using Orleans.Runtime;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The owner-signed admission set behind the eight membership methods. The first slice injects a
/// fake; the chain-backed reader arrives in a later slice. An address resolves through the
/// address-to-DID index and only an admitted DID may join or be reported.
/// </summary>
public interface IAdmissionList
{
    /// <summary>The DID bound to this enrolled silo address, or null when the address is unknown.</summary>
    string? Resolve(SiloAddress address);

    /// <summary>True when the DID carries a current owner-signed admission credential.</summary>
    bool IsAdmitted(string did);

    /// <summary>The enrolled node name bound to the address, or null when the address is unknown.</summary>
    string? Node(SiloAddress address);

    /// <summary>The registered 256-bit node boot, as 64 lowercase hex, or null when unknown.</summary>
    string? NodeBoot(SiloAddress address);
}
