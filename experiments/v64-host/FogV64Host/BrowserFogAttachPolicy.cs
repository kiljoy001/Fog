using System.Security.Cryptography.X509Certificates;
using NinePSharp.Fog;
using NinePSharp.Fog.Server;

namespace FogV64Host;

/// <summary>
/// The browser host's one local connection. It admits no certificate, one fixed
/// principal, and only the attach names the v64 guest actually sends.
/// This policy is constructed by this page only; Fog's TLS listener still uses
/// <see cref="FogNodePolicy"/> and its enrolled certificates.
/// </summary>
public sealed class BrowserFogAttachPolicy : IFogAttachPolicy
{
    private static readonly FogPrincipal Local =
        new("browser", "local", 1, new string('0', 64));

    public FogPrincipal Attach(string uname, string aname, X509Certificate2? certificate)
    {
        if (certificate is not null || aname is not ("" or "runtime") ||
            uname is not ("glenda" or "harvey" or "none"))
        {
            throw new FogException("denied");
        }

        return Local;
    }

    public void Check(FogPrincipal principal, X509Certificate2? certificate)
    {
        if (certificate is not null || principal != Local)
        {
            throw new FogException("denied");
        }
    }
}
