using NinePSharp.Constants;
using NinePSharp.Namespaces.Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Names the memory file systems <see cref="IFogRamGrain"/> serves.</summary>
public static class FogRam
{
    /// <summary>The resource provider's name.</summary>
    public const string Provider = "ramfs";

    /// <summary>The root of the file system named, to be mounted.</summary>
    public static ResourceHandleModel Root(string name) => new(new ResourceIdentityModel(Provider, name, 0), QidType.QTDIR, 0);
}
