using NinePSharp.Fog;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public class MembershipRoundTripTests
{
    [Fact]
    public async Task EveryStatusNameRoundTripsThroughTheTable()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        int port = 11300;
        foreach (SiloStatus status in Enum.GetValues<SiloStatus>())
        {
            var address = MembershipTestData.Address(port++);
            fixture.Admissions.Admit(address, "did:" + status);
            await fixture.InsertAsync(MembershipTestData.Entry(address, status));
            var snapshot = await fixture.Table.ReadRow(address);
            Assert.Equal(status, Assert.Single(snapshot.Members).Item1.Status);
        }
    }

    [Fact]
    public async Task NullAndEmptyNamesStayDistinct()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11310);
        fixture.Admissions.Admit(address, "did:names");
        await fixture.InsertAsync(MembershipTestData.Entry(address, hostName: null, siloName: string.Empty, roleName: "role"));

        var member = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1;
        Assert.Null(member.HostName);
        Assert.Equal(string.Empty, member.SiloName);
        Assert.Equal("role", member.RoleName);
    }

    [Fact]
    public async Task ALocalStartTimeIsConvertedToUtcWithoutGuessingTheReceiverZone()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11311);
        fixture.Admissions.Admit(address, "did:local");
        DateTime local = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Local);
        await fixture.InsertAsync(MembershipTestData.Entry(address, start: local));

        var start = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1.StartTime;
        Assert.Equal(DateTimeKind.Utc, start.Kind);
        Assert.Equal(local.ToUniversalTime(), start);
    }

    [Fact]
    public async Task AnUnspecifiedNonZeroTimeIsRejected()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11312);
        fixture.Admissions.Admit(address, "did:unspecified");
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.InsertRow(
            MembershipTestData.Entry(address, start: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)),
            MembershipTestData.Next(current)));
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public async Task ZeroUnspecifiedTicksAreTheUtcZeroSentinel()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11313);
        fixture.Admissions.Admit(address, "did:zero");
        DateTime zero = default;
        await fixture.InsertAsync(MembershipTestData.Entry(address, start: zero, alive: zero));

        var member = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1;
        Assert.Equal(DateTimeKind.Utc, member.StartTime.Kind);
        Assert.Equal(0, member.StartTime.Ticks);
        Assert.Equal(DateTimeKind.Utc, member.IAmAliveTime.Kind);
        Assert.Equal(0, member.IAmAliveTime.Ticks);
    }

    [Fact]
    public async Task SuspectVotesKeepTheirOrderAndRepeatedSuspectors()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11314);
        var first = MembershipTestData.Address(11315);
        var second = MembershipTestData.Address(11316);
        fixture.Admissions.Admit(address, "did:suspect");
        var votes = new List<Tuple<SiloAddress, DateTime>>
        {
            Tuple.Create(first, MembershipTestData.Start.AddMinutes(1)),
            Tuple.Create(second, MembershipTestData.Start.AddMinutes(2)),
            Tuple.Create(first, MembershipTestData.Start.AddMinutes(3)),
        };
        await fixture.InsertAsync(MembershipTestData.Entry(address, suspects: votes));

        var member = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1;
        Assert.Equal(votes, member.SuspectTimes);
    }

    [Fact]
    public async Task NegativeAndZeroZonesArePreserved()
    {
        await using var fixture = NewFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11317);
        fixture.Admissions.Admit(address, "did:zones");
        await fixture.InsertAsync(MembershipTestData.Entry(address, updateZone: int.MinValue, faultZone: 0));

        var member = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1;
        Assert.Equal(int.MinValue, member.UpdateZone);
        Assert.Equal(0, member.FaultZone);
    }

    /// <summary>A fixture on the table's store: the control host here, the data node's files in <see cref="MembershipRoundTripTestsOnFiles"/>.</summary>
    internal virtual MembershipTableFixture NewFixture(FogMembershipOptions? options = null) => new(options);
}
