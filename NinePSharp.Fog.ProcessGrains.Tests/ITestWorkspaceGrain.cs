using NinePSharp.Namespaces.Orleans;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>A writable workspace grain mounted at /tmp for the Dis tests.</summary>
public interface ITestWorkspaceGrain : IAncestryResourceGrain
{
}
