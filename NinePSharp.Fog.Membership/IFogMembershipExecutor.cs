using NinePSharp.Fog.Server;

namespace NinePSharp.Fog.Membership;

/// <summary>Runs one <c>fogmember-v1</c> operation where the cluster's table is kept.</summary>
public interface IFogMembershipExecutor
{
    /// <summary>Applies the request; <paramref name="read"/> asks for the rows and votes it reads.</summary>
    Task<FogMembershipResult> ExecuteAsync(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow>? entry,
        IReadOnlyList<FogMembershipVote>? votes,
        bool read,
        CancellationToken cancellationToken);
}
