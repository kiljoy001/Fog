using NinePSharp.Fog;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class MembershipTableTests
{
    [Fact]
    public async Task InitializeIsIdempotentAndStartsAtVersionZero()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync(true);
        var first = await fixture.Table.ReadAll();
        Assert.Equal(0, first.Version.Version);
        Assert.False(string.IsNullOrEmpty(first.Version.VersionEtag));
        Assert.Empty(first.Members);

        await fixture.InitializeAsync(true);
        var second = await fixture.Table.ReadAll();
        Assert.Equal(first.Version, second.Version);
    }

    [Fact]
    public async Task InitializeFalseReadsTheExistingTableAndDoesNotCreateAnother()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync(false);
        var snapshot = await fixture.Table.ReadAll();
        Assert.Equal(0, snapshot.Version.Version);
        Assert.Empty(snapshot.Members);
    }

    [Fact]
    public async Task InsertAndReadRowRoundTripOneAddress()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11111);
        await fixture.JoinAsync(address, "did:one");

        var snapshot = await fixture.Table.ReadRow(address);
        var member = Assert.Single(snapshot.Members);
        Assert.Equal(address, member.Item1.SiloAddress);
        Assert.Equal(SiloStatus.Joining, member.Item1.Status);
        Assert.False(string.IsNullOrEmpty(member.Item2));
        Assert.Equal(1, snapshot.Version.Version);
    }

    [Fact]
    public async Task AnAdmittedSiloThatHasNotJoinedHasNoRow()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11112);
        fixture.Admissions.Admit(address, "did:two");

        var snapshot = await fixture.Table.ReadRow(address);
        Assert.Empty(snapshot.Members);
        Assert.Equal(0, snapshot.Version.Version);
    }

    [Fact]
    public async Task AnUnadmittedAddressIsAbsentEvenWhenItIsEnrolled()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11113);
        fixture.Admissions.Enroll(address, "did:three");

        var snapshot = await fixture.Table.ReadRow(address);
        Assert.Empty(snapshot.Members);
    }

    [Fact]
    public async Task AnUnknownAddressIsAbsent()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();

        var snapshot = await fixture.Table.ReadRow(MembershipTestData.Address(11114));
        Assert.Empty(snapshot.Members);
    }

    [Fact]
    public async Task AnUnadmittedInsertIsRefused()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11115);
        fixture.Admissions.Enroll(address, "did:four");
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal("denied", error.Code);
        Assert.Equal(0, fixture.Host.Count);
    }

    [Fact]
    public async Task AnUnknownAddressInsertIsRefused()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(MembershipTestData.Address(11116)), MembershipTestData.Next(current)));
        Assert.Equal("denied", error.Code);
    }

    [Fact]
    public async Task InsertingTheSameAddressTwiceIsAConflict()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11117);
        await fixture.JoinAsync(address, "did:five");
        TableVersion current = await fixture.VersionAsync();

        Assert.False(await fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal(1, fixture.Host.Version);
    }

    [Fact]
    public async Task InsertWithAStaleTableEtagIsAConflict()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        await fixture.JoinAsync(MembershipTestData.Address(11118), "did:six");
        var attempted = MembershipTestData.Address(11119);
        fixture.Admissions.Admit(attempted, "did:six-b");
        TableVersion current = await fixture.VersionAsync();

        Assert.False(await fixture.Table.InsertRow(MembershipTestData.Entry(attempted), new TableVersion(current.Version + 1, "stale")));
        Assert.Equal(1, fixture.Host.Count);
    }

    [Fact]
    public async Task InsertWithANonSuccessorVersionIsAConflict()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var attempted = MembershipTestData.Address(11120);
        fixture.Admissions.Admit(attempted, "did:seven-b");
        TableVersion current = await fixture.VersionAsync();

        Assert.False(await fixture.Table.InsertRow(MembershipTestData.Entry(attempted), new TableVersion(current.Version + 2, current.VersionEtag)));
        Assert.Equal(0, fixture.Host.Count);
    }

    [Fact]
    public async Task UpdateRequiresTheRowAndBothEtags()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11121);
        await fixture.JoinAsync(address, "did:seven");
        TableVersion current = await fixture.VersionAsync();
        var snapshot = await fixture.Table.ReadRow(address);
        string etag = Assert.Single(snapshot.Members).Item2;

        Assert.False(await fixture.Table.UpdateRow(MembershipTestData.Entry(address, SiloStatus.Active), "stale", MembershipTestData.Next(current)));
        Assert.False(await fixture.Table.UpdateRow(MembershipTestData.Entry(address, SiloStatus.Active), etag, new TableVersion(current.Version + 1, "stale")));
        Assert.False(await fixture.Table.UpdateRow(MembershipTestData.Entry(MembershipTestData.Address(11122), SiloStatus.Active), etag, MembershipTestData.Next(current)));
        Assert.Equal(current, (await fixture.Table.ReadAll()).Version);
        Assert.Equal(SiloStatus.Joining, (await fixture.Table.ReadRow(address)).Members[0].Item1.Status);
    }

    [Fact]
    public async Task UpdateReplacesTheRowAndItsSuspectVotes()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11123);
        var peer = MembershipTestData.Address(11124);
        await fixture.JoinAsync(address, "did:eight");
        TableVersion current = await fixture.VersionAsync();
        var update = MembershipTestData.Entry(
            address,
            SiloStatus.Active,
            proxyPort: 564,
            hostName: string.Empty,
            siloName: "silo-two",
            roleName: null,
            updateZone: -3,
            faultZone: 7,
            suspects: [Tuple.Create(peer, MembershipTestData.Alive.AddMinutes(1))]);

        string etag = await fixture.UpdateAsync(update, current);
        var snapshot = await fixture.Table.ReadRow(address);
        var member = Assert.Single(snapshot.Members);
        Assert.NotEqual(etag, member.Item2);
        Assert.Equal(SiloStatus.Active, member.Item1.Status);
        Assert.Equal(564, member.Item1.ProxyPort);
        Assert.Equal(string.Empty, member.Item1.HostName);
        Assert.Null(member.Item1.RoleName);
        Assert.Equal(-3, member.Item1.UpdateZone);
        Assert.Equal(7, member.Item1.FaultZone);
        var vote = Assert.Single(member.Item1.SuspectTimes!);
        Assert.Equal(peer, vote.Item1);
        Assert.Equal(MembershipTestData.Alive.AddMinutes(1), vote.Item2);
        Assert.Equal(current.Version + 1, snapshot.Version.Version);
    }

    [Fact]
    public async Task AliveChangesOnlyTheAliveTimeAndNeverTheTableVersion()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11125);
        await fixture.JoinAsync(address, "did:nine", start: MembershipTestData.Start, alive: MembershipTestData.Start);
        var before = await fixture.Table.ReadRow(address);
        string etag = Assert.Single(before.Members).Item2;
        TableVersion version = before.Version;

        await fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address, alive: MembershipTestData.Alive));

        var after = await fixture.Table.ReadRow(address);
        var member = Assert.Single(after.Members);
        Assert.Equal(MembershipTestData.Alive, member.Item1.IAmAliveTime);
        Assert.Equal(SiloStatus.Joining, member.Item1.Status);
        Assert.Equal(etag, member.Item2);
        Assert.Equal(version, after.Version);
    }

    [Fact]
    public async Task AnOlderAliveTimeCannotMoveTheTimeBackward()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11126);
        await fixture.JoinAsync(address, "did:ten", alive: MembershipTestData.Alive);

        await fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address, alive: MembershipTestData.Alive.AddMinutes(-30)));

        var snapshot = await fixture.Table.ReadRow(address);
        Assert.Equal(MembershipTestData.Alive, snapshot.Members[0].Item1.IAmAliveTime);
    }

    [Fact]
    public async Task AliveOnAnAdmittedMissingRowIsAnIdempotentNoOp()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11127);
        fixture.Admissions.Admit(address, "did:eleven");

        await fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address));

        Assert.Empty((await fixture.Table.ReadRow(address)).Members);
        Assert.Equal(0, fixture.Host.Version);
    }

    [Fact]
    public async Task AliveForAnUnadmittedAddressIsRefused()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11128);
        fixture.Admissions.Enroll(address, "did:twelve");

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address)));
        Assert.Equal("denied", error.Code);
    }

    [Fact]
    public async Task CleanupRemovesOnlyOldDeadRowsAndAdvancesTheVersionOnce()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var deadOld = MembershipTestData.Address(11129);
        var deadNew = MembershipTestData.Address(11130);
        var activeOld = MembershipTestData.Address(11131);
        await fixture.JoinAsync(deadOld, "did:a", SiloStatus.Dead, start: MembershipTestData.Start.AddDays(-10), alive: MembershipTestData.Start.AddDays(-10));
        await fixture.JoinAsync(deadNew, "did:b", SiloStatus.Dead, start: MembershipTestData.Start.AddHours(-1), alive: MembershipTestData.Start.AddHours(-1));
        await fixture.JoinAsync(activeOld, "did:c", SiloStatus.Active, start: MembershipTestData.Start.AddDays(-10), alive: MembershipTestData.Start.AddDays(-10));

        await fixture.Table.CleanupDefunctSiloEntries(new DateTimeOffset(MembershipTestData.Start.AddDays(-5)));

        var snapshot = await fixture.Table.ReadAll();
        Assert.Equal(2, snapshot.Members.Count);
        Assert.DoesNotContain(snapshot.Members, member => member.Item1.SiloAddress == deadOld);
        Assert.Contains(snapshot.Members, member => member.Item1.SiloAddress == deadNew);
        Assert.Contains(snapshot.Members, member => member.Item1.SiloAddress == activeOld);
        Assert.Equal(4, snapshot.Version.Version);
    }

    [Fact]
    public async Task CleanupKeepsADeadRowWithASuspectVoteAfterTheCutoff()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var dead = MembershipTestData.Address(11132);
        var peer = MembershipTestData.Address(11133);
        await fixture.JoinAsync(
            dead,
            "did:d",
            SiloStatus.Dead,
            start: MembershipTestData.Start.AddDays(-10),
            alive: MembershipTestData.Start.AddDays(-10),
            suspects: [Tuple.Create(peer, MembershipTestData.Start.AddHours(-1))]);

        await fixture.Table.CleanupDefunctSiloEntries(new DateTimeOffset(MembershipTestData.Start.AddDays(-5)));

        Assert.Single((await fixture.Table.ReadAll()).Members);
        Assert.Equal(1, fixture.Host.Version);
    }

    [Fact]
    public async Task DeleteAllClearsRowsButNotAdmissionAndAdvancesTheVersion()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        await fixture.JoinAsync(MembershipTestData.Address(11134), "did:e");
        await fixture.JoinAsync(MembershipTestData.Address(11135), "did:f");
        TableVersion before = await fixture.VersionAsync();

        await fixture.Table.DeleteMembershipTableEntries(FakeMembershipControlHost.ClusterId);

        var snapshot = await fixture.Table.ReadAll();
        Assert.Empty(snapshot.Members);
        Assert.Equal(before.Version + 1, snapshot.Version.Version);
        Assert.NotEqual(before.VersionEtag, snapshot.Version.VersionEtag);

        var again = MembershipTestData.Address(11134);
        Assert.True(fixture.Admissions.IsAdmitted("did:e"));
        Assert.True(await fixture.Table.InsertRow(MembershipTestData.Entry(again), MembershipTestData.Next(snapshot.Version)));
    }

    [Fact]
    public async Task DeleteAllForAnotherClusterIsRefusedWithoutChangingRows()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        await fixture.JoinAsync(MembershipTestData.Address(11136), "did:g");

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.DeleteMembershipTableEntries("other-cluster"));
        Assert.Equal("cluster", error.Code);
        Assert.Single((await fixture.Table.ReadAll()).Members);
    }

    [Fact]
    public async Task ReadAllFiltersUnadmittedRowsSeededInTheSharedTable()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var admitted = MembershipTestData.Address(11137);
        var sealedOut = MembershipTestData.Address(11138);
        await fixture.JoinAsync(admitted, "did:h");
        fixture.Admissions.Enroll(sealedOut, "did:i");
        fixture.Host.Seed(MembershipTestData.Row(sealedOut, FogMemberStatus.Active));

        var snapshot = await fixture.Table.ReadAll();
        Assert.Single(snapshot.Members);
        Assert.Equal(admitted, snapshot.Members[0].Item1.SiloAddress);
    }

    [Fact]
    public async Task EverySuccessfulReplacementGetsANewVersionAndEtag()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var versions = new List<int>();
        var etags = new HashSet<string>(StringComparer.Ordinal) { (await fixture.VersionAsync()).VersionEtag };

        for (int index = 0; index < 5; index++)
        {
            var address = MembershipTestData.Address(11200 + index);
            fixture.Admissions.Admit(address, "did:" + index);
            TableVersion current = await fixture.VersionAsync();
            Assert.True(await fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
            TableVersion next = await fixture.VersionAsync();
            Assert.True(next.Version > current.Version);
            Assert.True(etags.Add(next.VersionEtag));
            versions.Add(next.Version);
        }

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, versions);
    }

    [Fact]
    public async Task InitializeWithAWrongServiceIsAProtocolFailure()
    {
        await using var fixture = new MembershipTableFixture(
            new FogMembershipOptions("other-service", FakeMembershipControlHost.ClusterId, TimeSpan.FromSeconds(30)));

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.InitializeMembershipTable(true));
        Assert.Equal("cluster", error.Code);
    }
}
