using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests.Support;

internal sealed class MembershipTableFixture : IAsyncDisposable
{
    internal MembershipTableFixture(FogMembershipOptions? options = null)
        : this(new FakeMembershipControlHost(), options)
    {
    }

    internal MembershipTableFixture(IMembershipTableHost host, FogMembershipOptions? options = null)
    {
        Host = host;
        Admissions = new FakeAdmissionList();
        Options = options ?? new FogMembershipOptions(
            FakeMembershipControlHost.ServiceId,
            FakeMembershipControlHost.ClusterId,
            TimeSpan.FromSeconds(30));
        Table = new FogMembershipTable(Host.Executor(Options), Admissions, Options);
        Gateway = new FogGatewayListProvider(Table, Options);
    }

    public IMembershipTableHost Host { get; }

    /// <summary>The control host, for tests of its transport and of its replies going wrong.</summary>
    public FakeMembershipControlHost Control => (FakeMembershipControlHost)Host;

    public FakeAdmissionList Admissions { get; }

    public FogMembershipOptions Options { get; }

    public FogMembershipTable Table { get; }

    public FogGatewayListProvider Gateway { get; }

    public async ValueTask DisposeAsync() => await Host.DisposeAsync();

    /// <summary>A fixture whose table is kept as files, as on the cluster's data node.</summary>
    internal static MembershipTableFixture OnFiles(FogMembershipOptions? options = null) => new(new FileMembershipTableHost(), options);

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
