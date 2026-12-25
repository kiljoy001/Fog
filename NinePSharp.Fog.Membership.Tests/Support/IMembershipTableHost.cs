namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>Where a test's membership table is kept: the control host, or the data node's table file.</summary>
internal interface IMembershipTableHost : IAsyncDisposable
{
    int Version { get; }

    string TableEtag { get; }

    int Count { get; }

    /// <summary>Inserts a row without going through admission, for read/cleanup/gateway fixtures.</summary>
    void Seed(FogMembershipRow row, params FogMembershipVote[] votes);

    /// <summary>The executor a table built on this host runs its operations in.</summary>
    IFogMembershipExecutor Executor(FogMembershipOptions options);
}
