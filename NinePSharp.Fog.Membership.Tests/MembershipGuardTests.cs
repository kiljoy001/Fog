using System.Net;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class MembershipGuardTests
{
    [Fact]
    public async Task ConstructorNullsAreRejected()
    {
        await using var fixture = new MembershipTableFixture();
        Assert.Throws<ArgumentNullException>(() => new FogMembershipTable((NinePSharp.Fog.Server.FogTransactionClient)null!, fixture.Admissions, fixture.Options));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipTable(fixture.Control.Client, null!, fixture.Options));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipTable(fixture.Control.Client, fixture.Admissions, null!));
        Assert.Throws<ArgumentNullException>(() => new FogGatewayListProvider(null!, fixture.Options));
        Assert.Throws<ArgumentNullException>(() => new FogGatewayListProvider(fixture.Table, null!));
    }

    [Fact]
    public async Task ExecutorsAndTheTableOverThemRefuseNulls()
    {
        await using var fixture = new MembershipTableFixture();
        IFogMembershipExecutor executor = fixture.Control.Executor(fixture.Options);
        Assert.Throws<ArgumentNullException>(() => new FogMembershipTable((IFogMembershipExecutor)null!, fixture.Admissions, fixture.Options));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipTable(executor, fixture.Admissions, null!));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipControlExecutor(null!, fixture.Options));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipControlExecutor(fixture.Control.Client, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new FogMembershipControlExecutor(fixture.Control.Client, fixture.Options).ExecuteAsync(null!, null, null, false, default));
    }

    [Fact]
    public async Task MethodNullsAreRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        MembershipEntry entry = MembershipTestData.Entry(MembershipTestData.Address(11600));
        var version = new TableVersion(1, "etag");

        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.ReadRow(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.InsertRow(null!, version));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.InsertRow(entry, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.UpdateRow(null!, "etag", version));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.UpdateRow(entry, null!, version));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.UpdateRow(entry, "etag", null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Table.UpdateIAmAlive(null!));
    }

    [Fact]
    public async Task GatewayInitializationReadsWithoutCreating()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.Gateway.InitializeGatewayListProvider();
        Assert.False(fixture.Control.LastTryInit);
    }

    [Fact]
    public async Task ReadRowFiltersASeededUnadmittedRow()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11601);
        fixture.Admissions.Enroll(address, "did:unadmitted");
        fixture.Host.Seed(MembershipTestData.Row(address, FogMemberStatus.Active));

        Assert.Empty((await fixture.Table.ReadRow(address)).Members);
    }

    [Fact]
    public async Task ReadAllFiltersASeededRowForABoundAddressWithoutADid()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11602);
        fixture.Admissions.BindOnly(address, "node", new string('a', 64));
        fixture.Host.Seed(MembershipTestData.Row(address, FogMemberStatus.Active));

        Assert.Empty((await fixture.Table.ReadAll()).Members);
    }

    [Fact]
    public async Task AnInsertWithAPartialNodeBindingIsRefused()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11603);
        fixture.Admissions.AdmitWithNodeOnly(address, "did:partial");
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal("denied", error.Code);
    }

    [Fact]
    public async Task AnInsertForABoundAddressWithoutADidIsRefused()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11604);
        fixture.Admissions.BindOnly(address, "node", new string('a', 64));
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal("denied", error.Code);
    }

    [Fact]
    public async Task ReadAllAttachesOnlyEachTargetsVotes()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var first = MembershipTestData.Address(11610);
        var second = MembershipTestData.Address(11611);
        var firstPeer = MembershipTestData.Address(11612);
        var secondPeer = MembershipTestData.Address(11613);
        await fixture.JoinAsync(first, "did:first", suspects: [Tuple.Create(firstPeer, MembershipTestData.Start)]);
        await fixture.JoinAsync(second, "did:second", suspects: [Tuple.Create(secondPeer, MembershipTestData.Start)]);

        var snapshot = await fixture.Table.ReadAll();
        foreach (var member in snapshot.Members)
        {
            SiloAddress expected = member.Item1.SiloAddress == first ? firstPeer : secondPeer;
            Assert.Equal(expected, Assert.Single(member.Item1.SuspectTimes!).Item1);
        }
    }

    [Fact]
    public async Task AnIpv4MappedAddressIsNormalizedToIpv4()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var canonical = MembershipTestData.Address(11620);
        fixture.Admissions.Admit(canonical, "did:mapped");
        var mapped = SiloAddress.New(IPAddress.Parse("::ffff:127.0.0.1"), 11620, 1);
        TableVersion current = await fixture.VersionAsync();

        Assert.True(await fixture.Table.InsertRow(MembershipTestData.Entry(mapped), MembershipTestData.Next(current)));
        Assert.Equal(canonical, Assert.Single((await fixture.Table.ReadRow(canonical)).Members).Item1.SiloAddress);
    }

    [Fact]
    public async Task AReadWithTheWrongReplyOperationIsRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.CorruptOp = true;

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadAll());
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public async Task AReadWithTheWrongRowCountIsRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.CorruptRowCount = true;

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadAll());
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public async Task AWriteDoesNotApplyTheReadRowCountCheck()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11630);
        fixture.Admissions.Admit(address, "did:write");
        TableVersion current = await fixture.VersionAsync();
        fixture.Control.CorruptRowCount = true;

        Assert.True(await fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
    }

    [Fact]
    public async Task AnOperationBeforeInitializeIsNotReady()
    {
        await using var fixture = new MembershipTableFixture();
        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadAll());
        Assert.Equal("not-ready", error.Code);
    }

    [Fact]
    public async Task DeleteAllFailureIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.DeleteAll, "unavailable");

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.DeleteMembershipTableEntries(FakeMembershipControlHost.ClusterId));
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task CleanupFailureIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.Cleanup, "unavailable");

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.CleanupDefunctSiloEntries(new DateTimeOffset(MembershipTestData.Start)));
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task ReadRowFailureIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.ReadRow, "unavailable");

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadRow(MembershipTestData.Address(11631)));
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task ReadAllFailureIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.ReadAll, "unavailable");

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadAll());
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task AliveFailureIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11632);
        fixture.Admissions.Admit(address, "did:alive");
        fixture.Control.ForcedFailure = (FogMembershipOp.Alive, "unavailable");

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address)));
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task InsertUnexpectedErrorIsThrown()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11633);
        fixture.Admissions.Admit(address, "did:unexpected");
        TableVersion current = await fixture.VersionAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.Insert, "invalid");

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal("invalid", error.Code);
    }

    [Fact]
    public async Task InsertFailureWithoutAnErrorUsesUnavailable()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11634);
        fixture.Admissions.Admit(address, "did:silent");
        TableVersion current = await fixture.VersionAsync();
        fixture.Control.ForcedFailure = (FogMembershipOp.Insert, null);

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
        Assert.Equal("unavailable", error.Code);
    }

    [Fact]
    public async Task ReadRowWithTooManyEntriesIsRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11635);
        await fixture.JoinAsync(address, "did:two-rows");
        fixture.Control.CorruptReadRowCount = true;

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadRow(address));
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public async Task AReadRowWithoutARowEtagIsRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11636);
        await fixture.JoinAsync(address, "did:no-etag");
        fixture.Control.CorruptRowEtag = true;

        var error = await Assert.ThrowsAsync<FogException>(() => fixture.Table.ReadRow(address));
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public async Task AnEntryWithNullSuspectTimesInserts()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11637);
        fixture.Admissions.Admit(address, "did:no-suspects");
        MembershipEntry entry = MembershipTestData.Entry(address);
        entry.SuspectTimes = null!;
        TableVersion current = await fixture.VersionAsync();

        Assert.True(await fixture.Table.InsertRow(entry, MembershipTestData.Next(current)));
        var member = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item1;
        Assert.Empty(member.SuspectTimes!);
    }

    [Fact]
    public async Task AnUnknownOrleansStatusIsRejected()
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var address = MembershipTestData.Address(11638);
        fixture.Admissions.Admit(address, "did:bad-status");
        TableVersion current = await fixture.VersionAsync();

        var error = await Assert.ThrowsAsync<FogException>(() =>
            fixture.Table.InsertRow(MembershipTestData.Entry(address, (SiloStatus)99), MembershipTestData.Next(current)));
        Assert.Equal("invalid-request", error.Code);
    }

    [Fact]
    public void AnUnknownStoredStatusIsRejected()
    {
        var error = Assert.Throws<FogException>(() => FogMembershipTable.FromStatus((FogMemberStatus)99));
        Assert.Equal("invalid-request", error.Code);
    }
}
