using FsCheck.Xunit;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class MembershipProperties
{
    [Property(MaxTest = 8)]
    public async Task InsertedVersionsAreStrictlyIncreasingAndEtagsNeverRepeat(byte count)
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var etags = new HashSet<string>(StringComparer.Ordinal) { (await fixture.VersionAsync()).VersionEtag };
        int version = 0;
        int rows = count % 5;
        for (int index = 0; index < rows; index++)
        {
            var address = MembershipTestData.Address(11500 + index);
            fixture.Admissions.Admit(address, "did:" + index);
            TableVersion current = await fixture.VersionAsync();
            Assert.Equal(version, current.Version);
            Assert.True(await fixture.Table.InsertRow(MembershipTestData.Entry(address), MembershipTestData.Next(current)));
            TableVersion next = await fixture.VersionAsync();
            version++;
            Assert.Equal(version, next.Version);
            Assert.True(etags.Add(next.VersionEtag));
        }
    }

    [Property(MaxTest = 8)]
    public async Task AStaleTableEtagNeverApplies(byte portOffset)
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        await fixture.JoinAsync(MembershipTestData.Address(11510), "did:one");
        var address = MembershipTestData.Address(11511 + (portOffset % 16));
        fixture.Admissions.Admit(address, "did:two");
        TableVersion current = await fixture.VersionAsync();

        Assert.False(await fixture.Table.InsertRow(
            MembershipTestData.Entry(address),
            new TableVersion(current.Version + 1, current.VersionEtag + "-stale")));
        Assert.Equal(1, fixture.Host.Count);
        Assert.Equal(current, (await fixture.Table.ReadAll()).Version);
    }

    [Property(MaxTest = 100)]
    public void EveryGeneratedRowRoundTrips(byte a, byte b, byte c, bool nil, bool empty)
    {
        FogMemberStatus status = Enum.GetValues<FogMemberStatus>()[a % 7];
        var row = new FogMembershipRow(
            "node-" + a,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData([a])),
            "127.0.0.1",
            1 + (((a * 256) + b) % 65535),
            c - 128,
            status,
            a % 3 == 0 ? 0 : 1 + (b % 65535),
            nil ? null : empty ? string.Empty : "host-" + b,
            empty ? string.Empty : "silo-" + c,
            nil ? null : "role-" + a,
            b - 128,
            c - 128,
            FogMembershipTime.FormatTicks(a),
            FogMembershipTime.FormatTicks(c),
            null);

        Assert.Equal(row, Assert.Single(FogMembershipCodec.ParseRows(FogMembershipCodec.SerializeRows([row]))));
    }

    [Property(MaxTest = 100)]
    public void EveryGeneratedVoteRoundTrips(byte a, byte b)
    {
        var vote = new FogMembershipVote(
            "127.0.0.1",
            1 + a,
            b - 128,
            a % 7,
            "::1",
            2 + b,
            a - 128,
            FogMembershipTime.FormatTicks(b));
        Assert.Equal(vote, Assert.Single(FogMembershipCodec.ParseVotes(FogMembershipCodec.SerializeVotes([vote]))));
    }

    [Property(MaxTest = 8)]
    public async Task ReadAllContainsExactlyTheAdmittedRows(byte mask)
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var admitted = new List<SiloAddress>();
        for (int index = 0; index < 4; index++)
        {
            var address = MembershipTestData.Address(11520 + index);
            if ((mask & (1 << index)) != 0)
            {
                await fixture.JoinAsync(address, "did:" + index);
                admitted.Add(address);
            }
            else
            {
                fixture.Admissions.Enroll(address, "did:" + index);
                fixture.Host.Seed(MembershipTestData.Row(address, FogMemberStatus.Active, proxyPort: 6000 + index));
            }
        }

        var snapshot = await fixture.Table.ReadAll();
        Assert.Equal(admitted.Count, snapshot.Members.Count);
        Assert.Equal(admitted.OrderBy(address => address.ToString()), snapshot.Members.Select(member => member.Item1.SiloAddress).OrderBy(address => address.ToString()));
    }

    [Property(MaxTest = 8)]
    public async Task GatewaysAreOnlyActiveAdmittedRowsWithANonzeroProxyPort(byte mask)
    {
        await using var fixture = new MembershipTableFixture();
        await fixture.InitializeAsync();
        var expected = new List<string>();
        for (int index = 0; index < 4; index++)
        {
            var address = MembershipTestData.Address(11530 + index);
            bool active = (mask & (1 << index)) != 0;
            bool proxy = (mask & (1 << (index + 4))) != 0;
            bool admitted = index % 2 == 0;
            int proxyPort = proxy ? 6100 + index : 0;
            var row = MembershipTestData.Row(address, active ? FogMemberStatus.Active : FogMemberStatus.Created, proxyPort);
            if (admitted)
            {
                fixture.Admissions.Admit(address, "did:" + index);
                await fixture.InsertAsync(MembershipTestData.Entry(address, active ? SiloStatus.Active : SiloStatus.Created, proxyPort));
                if (active && proxy)
                {
                    expected.Add($"gwy.tcp://127.0.0.1:{proxyPort}/{address.Generation}");
                }
            }
            else
            {
                fixture.Admissions.Enroll(address, "did:" + index);
                fixture.Host.Seed(row);
            }
        }

        await fixture.Gateway.InitializeGatewayListProvider();
        Assert.Equal(expected.Order(), (await fixture.Gateway.GetGateways()).Select(uri => uri.ToString()).Order());
    }
}
