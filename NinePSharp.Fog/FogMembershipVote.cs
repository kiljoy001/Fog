namespace NinePSharp.Fog;

/// <summary>One bounded <c>fogmembervotes-v1</c> row.</summary>
public sealed record FogMembershipVote(
    string TargetIp,
    int TargetPort,
    int TargetGeneration,
    int Ordinal,
    string SuspectorIp,
    int SuspectorPort,
    int SuspectorGeneration,
    string VoteTicks);
