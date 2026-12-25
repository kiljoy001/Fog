using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public class GatewayListProviderTests
{
    [Fact]
    public async Task OnlyActiveAdmittedRowsWithANonzeroProxyPortBecomeGateways()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var active = MembershipTestData.Address(11400);
        var created = MembershipTestData.Address(11401);
        var noProxy = MembershipTestData.Address(11402);
        var unadmitted = MembershipTestData.Address(11403);
        await fixture.JoinAsync(active, "did:active", SiloStatus.Active, proxyPort: 6000);
        await fixture.JoinAsync(created, "did:created", SiloStatus.Created, proxyPort: 6001);
        await fixture.JoinAsync(noProxy, "did:noproxy", SiloStatus.Active, proxyPort: 0);
        fixture.Admissions.Enroll(unadmitted, "did:unadmitted");
        fixture.Host.Seed(MembershipTestData.Row(unadmitted, FogMemberStatus.Active, proxyPort: 6003));

        await fixture.Gateway.InitializeGatewayListProvider();
        var gateways = await fixture.Gateway.GetGateways();

        Assert.Equal(new[] { $"gwy.tcp://{active.Endpoint.Address}:6000/{active.Generation}" }, gateways.Select(uri => uri.ToString()));
    }

    [Fact]
    public async Task AnIPv6GatewayIsBracketed()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address("::1", 11410, 9);
        await fixture.JoinAsync(address, "did:ipv6", SiloStatus.Active, proxyPort: 6004);

        await fixture.Gateway.InitializeGatewayListProvider();
        var gateway = Assert.Single(await fixture.Gateway.GetGateways());
        Assert.Equal("gwy.tcp://[::1]:6004/9", gateway.ToString());
    }

    [Fact]
    public async Task AnEmptyTablePublishesNoGateways()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();

        await fixture.Gateway.InitializeGatewayListProvider();
        Assert.Empty(await fixture.Gateway.GetGateways());
    }

    [Fact]
    public async Task TheProviderIsUpdatableAndUsesTheConfiguredStaleness()
    {
        await using var fixture = NewFixture();
        Assert.True(fixture.Gateway.IsUpdatable);
        Assert.Equal(TimeSpan.FromSeconds(30), fixture.Gateway.MaxStaleness);
    }

    /// <summary>A fixture on the table's store: the control host here, the data node's files in <see cref="GatewayListProviderTestsOnFiles"/>.</summary>
    internal virtual MembershipTableFixture NewFixture(FogMembershipOptions? options = null) => new(options);
}
