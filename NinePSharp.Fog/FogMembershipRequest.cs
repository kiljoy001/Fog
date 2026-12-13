namespace NinePSharp.Fog;

/// <summary>One bounded <c>fogmemberop-v1</c> row. Unused columns are omitted, which is semantic nil.</summary>
public sealed record FogMembershipRequest(
    FogMembershipOp Op,
    string ServiceId,
    string ClusterId,
    string? ControlBoot,
    bool TryInit,
    string? Ip,
    int? Port,
    int? Generation,
    int? TableVersion,
    string? TableEtag,
    string? RowEtag,
    string? BeforeTicks);
