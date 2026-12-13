using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests.Support;

internal sealed class MembershipTableFixture : IAsyncDisposable
{
    internal MembershipTableFixture(FogMembershipOptions? options = null)
    {
        Host = new FakeMembershipControlHost();
        Admissions = new FakeAdmissionList();
        Options = options ?? new FogMembershipOptions(
            FakeMembershipControlHost.ServiceId,
            FakeMembershipControlHost.ClusterId,
            TimeSpan.FromSeconds(30));
        Table = new FogMembershipTable(Host.Client, Admissions, Options);
        Gateway = new FogGatewayListProvider(Table, Options);
    }

    public FakeMembershipControlHost Host { get; }

    public FakeAdmissionList Admissions { get; }

    public FogMembershipOptions Options { get; }

    public FogMembershipTable Table { get; }

    public FogGatewayListProvider Gateway { get; }

    public async ValueTask DisposeAsync() => await Host.DisposeAsync();

    internal async Task InitializeAsync(bool tryInit = true) => await Table.InitializeMembershipTable(tryInit);

    internal async Task<TableVersion> VersionAsync() => (await Table.ReadAll()).Version;

    internal async Task<SiloAddress> JoinAsync(
        SiloAddress address,
        string did,
        SiloStatus status = SiloStatus.Joining,
        int proxyPort = 0,
        DateTime? start = null,
        DateTime? alive = null,
        List<Tuple<SiloAddress, DateTime>>? suspects = null)
    {
        Admissions.Admit(address, did);
        await InsertAsync(MembershipTestData.Entry(address, status, proxyPort, start: start, alive: alive, suspects: suspects));
        return address;
    }

    internal async Task InsertAsync(MembershipEntry entry)
    {
        TableVersion current = await VersionAsync();
        Assert.True(await Table.InsertRow(entry, MembershipTestData.Next(current)));
    }

    internal async Task<string> UpdateAsync(MembershipEntry entry, TableVersion current)
    {
        var snapshot = await Table.ReadRow(entry.SiloAddress);
        string etag = Assert.Single(snapshot.Members).Item2;
        Assert.True(await Table.UpdateRow(entry, etag, MembershipTestData.Next(current)));
        return etag;
    }
}
