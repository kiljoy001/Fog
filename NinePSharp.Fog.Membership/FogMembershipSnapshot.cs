using System.Globalization;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Membership;

/// <summary>A whole <c>fogmember-v1</c> table: whose it is, boot, version, etag, the etag sequence, rows and votes.</summary>
public sealed record FogMembershipSnapshot(
    string ServiceId,
    string ClusterId,
    string Boot,
    int Version,
    string TableEtag,
    long Sequence,
    IReadOnlyList<FogMembershipRow> Rows,
    IReadOnlyList<FogMembershipVote> Votes);
