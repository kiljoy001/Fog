namespace NinePSharp.Fog;

/// <summary>The exact <c>fogmember-v1</c> status names; never an unchecked numeric cast.</summary>
public enum FogMemberStatus
{
    None,
    Created,
    Joining,
    Active,
    ShuttingDown,
    Stopping,
    Dead,
}
