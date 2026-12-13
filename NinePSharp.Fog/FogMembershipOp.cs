namespace NinePSharp.Fog;

/// <summary>The eight membership operations carried by a <c>fogmemberop-v1</c> request.</summary>
public enum FogMembershipOp
{
    Init,
    ReadRow,
    ReadAll,
    Insert,
    Update,
    Alive,
    Cleanup,
    DeleteAll,
}
