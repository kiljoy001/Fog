using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The placement strategy that honours a process grain's placement hint.</summary>
[GenerateSerializer]
public sealed class FogProcessPlacementStrategy : PlacementStrategy
{
}
