using System.Globalization;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Membership;

/// <summary>A request's outcome: its reply, the rows and votes it read, and whether the table changed.</summary>
public sealed record FogMembershipResult(
    FogMembershipReply Reply,
    IReadOnlyList<FogMembershipRow> Entries,
    IReadOnlyList<FogMembershipVote> Votes,
    bool Changed);
