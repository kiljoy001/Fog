namespace NinePSharp.Fog;

/// <summary>One bounded <c>fogmember-v1</c> row; <c>row_etag</c> is nil on input.</summary>
public sealed record FogMembershipRow(
    string Node,
    string NodeBoot,
    string Ip,
    int Port,
    int Generation,
    FogMemberStatus Status,
    int ProxyPort,
    string? HostName,
    string? SiloName,
    string? RoleName,
    int UpdateZone,
    int FaultZone,
    string StartTicks,
    string AliveTicks,
    string? RowEtag);
