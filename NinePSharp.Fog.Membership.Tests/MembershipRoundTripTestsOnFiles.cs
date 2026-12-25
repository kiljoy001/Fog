using NinePSharp.Fog.Membership.Tests.Support;

namespace NinePSharp.Fog.Membership.Tests;

/// <summary>The same tests, with the table kept as slot files under an exclusive lock, as on the data node.</summary>
public sealed class MembershipRoundTripTestsOnFiles : MembershipRoundTripTests
{
    internal override MembershipTableFixture NewFixture(FogMembershipOptions? options = null) => MembershipTableFixture.OnFiles(options);
}
