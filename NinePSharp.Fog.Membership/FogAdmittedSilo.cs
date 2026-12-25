using System.Net;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// One silo endpoint the cluster's operator admitted: the node it runs on and that node's
/// registered 256-bit boot, as 64 lowercase hex.
/// </summary>
public sealed record FogAdmittedSilo(IPEndPoint Endpoint, string Node, string NodeBoot);
