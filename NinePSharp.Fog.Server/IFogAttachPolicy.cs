using System.Security.Cryptography.X509Certificates;

namespace NinePSharp.Fog.Server;

/// <summary>
/// Decides who may attach to a Fog file tree and whether a principal is still admitted.
/// The enrolled-node TLS listener uses <see cref="FogNodePolicy"/>; a browser host can
/// supply its own policy for its one local connection.
/// </summary>
public interface IFogAttachPolicy
{
    /// <summary>Admits an attach request and returns the principal it acts as.</summary>
    FogPrincipal Attach(string uname, string aname, X509Certificate2? certificate);

    /// <summary>Fails closed when the principal or its transport is no longer admitted.</summary>
    void Check(FogPrincipal principal, X509Certificate2? certificate);
}
