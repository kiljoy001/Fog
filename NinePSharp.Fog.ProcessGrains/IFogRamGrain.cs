using NinePSharp.Namespaces.Orleans;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>
/// A ramfs(4) of the cluster's: files kept in memory, for a namespace to mount on /tmp. The files
/// are whoever's namespace mounts the grain's key, and are gone with the silo that holds them.
/// </summary>
[Alias("NinePSharp.Fog.ProcessGrains.IFogRamGrain")]
public interface IFogRamGrain : IWStatResourceGrain, IAncestryResourceGrain
{
}
