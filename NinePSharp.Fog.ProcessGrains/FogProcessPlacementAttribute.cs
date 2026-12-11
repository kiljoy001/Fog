using Orleans.Placement;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Places a process grain where the request's placement hint names, or on a compatible silo.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class FogProcessPlacementAttribute : PlacementAttribute
{
    /// <summary>Creates the attribute with the process placement strategy.</summary>
    public FogProcessPlacementAttribute()
        : base(new FogProcessPlacementStrategy())
    {
    }
}
