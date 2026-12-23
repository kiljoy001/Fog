using NinePSharp.Fog.Membership;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class MembershipOptionsTests
{
    [Fact]
    public void ValidIdentifiersAndBoundsAreAccepted()
    {
        var options = new FogMembershipOptions("svc.A_b-1", new string('c', 64), TimeSpan.FromTicks(1), 1, 1);
        Assert.Equal("svc.A_b-1", options.ServiceId);
        Assert.Equal(new string('c', 64), options.ClusterId);
        Assert.Equal(TimeSpan.FromTicks(1), options.MaxStaleness);
        Assert.Equal(1, options.MaximumBytes);
        Assert.Equal(1, options.MaximumRows);
    }

    [Theory]
    [InlineData("", "cluster")]
    [InlineData(".", "cluster")]
    [InlineData("..", "cluster")]
    [InlineData("bad/id", "cluster")]
    [InlineData("service", "")]
    [InlineData("service", ".")]
    [InlineData("service", "..")]
    [InlineData("service", "bad id")]
    public void InvalidIdentifiersAreRejected(string service, string cluster) =>
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions(service, cluster, TimeSpan.FromSeconds(1)));

    [Fact]
    public void InvalidOptionsCarryTheDeclaredMessage()
    {
        var error = Assert.Throws<ArgumentException>(() => new FogMembershipOptions(string.Empty, "cluster", TimeSpan.FromSeconds(1)));
        Assert.Equal("Invalid membership options.", error.Message);
    }

    [Fact]
    public void AnOverlongIdentifierIsRejected() =>
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions(new string('a', 65), "cluster", TimeSpan.FromSeconds(1)));

    [Fact]
    public void AllAllowedIdentifierCharactersAreAccepted()
    {
        const string identifier = "azAZ09._-";
        var options = new FogMembershipOptions(identifier, identifier, TimeSpan.FromSeconds(1));
        Assert.Equal(identifier, options.ServiceId);
        Assert.Equal(identifier, options.ClusterId);
    }

    [Fact]
    public void ANonPositiveStalenessOrBoundIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions("service", "cluster", TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions("service", "cluster", TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions("service", "cluster", TimeSpan.FromSeconds(1), 0));
        Assert.Throws<ArgumentException>(() => new FogMembershipOptions("service", "cluster", TimeSpan.FromSeconds(1), 1, 0));
    }
}
