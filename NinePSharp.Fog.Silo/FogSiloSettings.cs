using System.Net;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Membership;
using NinePSharp.Fog.Wasm;
using NinePSharp.Namespaces.Orleans;

namespace NinePSharp.Fog.Silo;

/// <summary>What one machine's silo is told by its operator.</summary>
/// <param name="Cluster">The cluster the silo joins.</param>
/// <param name="Admissions">The silos the operator admits, this one among them.</param>
/// <param name="Silo">The address the other silos reach this one at.</param>
/// <param name="GatewayPort">The port clients reach it at, on the same address.</param>
/// <param name="Machine">
/// A process of the machine's own kernel, with the cluster's data node mounted in its namespace.
/// Mounting it, and authenticating to it, is the machine's boot's work and not the silo's.
/// </param>
/// <param name="Directory">The cluster's directory on that mount, such as <c>/n/cluster</c>.</param>
public sealed record FogSiloSettings(
    FogMembershipOptions Cluster,
    IAdmissionList Admissions,
    IPEndPoint Silo,
    int GatewayPort,
    Process Machine,
    string Directory)
{
    /// <summary>The resources a process's namespace may mount, beside the shared root and the ramfs.</summary>
    public IReadOnlyList<ResourceProviderRegistration> Resources { get; init; } = [];

    /// <summary>What a WASM program may use, or null for the loader's own limits.</summary>
    public WasmLimits? Limits { get; init; }

    /// <summary>The helper each WASM program runs in, a process of the host's own that a kill can end.</summary>
    public string WasmHelper { get; init; } = Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll");

    /// <summary>The time a program sees.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;
}
