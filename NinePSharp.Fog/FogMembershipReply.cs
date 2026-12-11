namespace NinePSharp.Fog;

/// <summary>One bounded <c>fogmemberreply-v1</c> row.</summary>
public sealed record FogMembershipReply(
    FogMembershipOp Op,
    string ControlBoot,
    bool Ok,
    string? Error,
    int TableVersion,
    string TableEtag,
    int RowCount);
