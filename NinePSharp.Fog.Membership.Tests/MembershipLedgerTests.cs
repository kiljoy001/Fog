using NinePSharp.Fog.Membership.Tests.Support;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

/// <summary>
/// The ledger by itself, with no table or executor in front of it: what each operation refuses
/// and why, the order its rows and votes come back in, how its keys and etags are spelled, and
/// which rows a cleanup may drop.
/// </summary>
public sealed class MembershipLedgerTests
{
    private const string Service = "fog-test";
    private const string Cluster = "cluster-test";

    [Fact]
    public void ALedgerSaysWhyItRefusesAName()
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => new FogMembershipLedger("s t", "c"));
        Assert.Equal("A table's service and cluster are plain names.", refused.Message);
    }

    [Fact]
    public void ARequestNamingAnotherBootIsRefusedAsBoot()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        FogMembershipResult result = ledger.Apply(Request(ledger, FogMembershipOp.ReadAll) with { ControlBoot = "other" }, [], []);
        Refused(result, "boot");
    }

    [Fact]
    public void AnOperationTheLedgerDoesNotKnowIsInvalid()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        Refused(ledger.Apply(Request(ledger, (FogMembershipOp)99), [], []), "invalid");
    }

    [Fact]
    public void EtagsAreTheBootAndACount()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        Assert.Equal(ledger.Boot + "-1", ledger.TableEtag);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7100), FogMemberStatus.Active));
        Assert.Equal(ledger.Boot + "-2", Assert.Single(ledger.Snapshot().Rows).RowEtag);
    }

    [Fact]
    public void KeysKeepAddressPortAndGenerationApart()
    {
        // Without the separators, 10.0.0.1:12 and 10.0.0.11:2 would be one key, as would port 1
        // generation 23 and port 12 generation 3.
        var ledger = new FogMembershipLedger(Service, Cluster);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address("10.0.0.1", 12, 3)));
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address("10.0.0.11", 2, 3)));
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address("10.0.0.1", 1, 23)));
        Assert.Equal(3, ledger.Count);
    }

    [Fact]
    public void ASnapshotListsRowsAndVotesInKeyOrder()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        SiloAddress late = MembershipTestData.Address("10.0.0.1", 7101, 10);
        SiloAddress early = MembershipTestData.Address("10.0.0.1", 7101, 1);
        SiloAddress by = MembershipTestData.Address(7102);

        // Generation 1's vote 5 sorts before generation 10's vote 0 only while the ordinal is set
        // apart from the key; vote 5 before vote 10 only while ordinals are padded.
        ledger.Seed(MembershipTestData.Row(late), MembershipTestData.Vote(late, 0, by));
        ledger.Seed(
            MembershipTestData.Row(early),
            MembershipTestData.Vote(early, 10, by),
            MembershipTestData.Vote(early, 5, by));

        FogMembershipSnapshot snapshot = ledger.Snapshot();
        Assert.Equal([1, 10], snapshot.Rows.Select(row => row.Generation));
        Assert.Equal(
            [(1, 5), (1, 10), (10, 0)],
            snapshot.Votes.Select(vote => (vote.TargetGeneration, vote.Ordinal)));
    }

    [Fact]
    public void ReadAllListsVotesByAddressPortGenerationAndOrdinal()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        SiloAddress by = MembershipTestData.Address(7199);
        SiloAddress[] targets =
        [
            MembershipTestData.Address("10.0.0.2", 1, 1),
            MembershipTestData.Address("10.0.0.1", 2, 1),
            MembershipTestData.Address("10.0.0.1", 1, 2),
            MembershipTestData.Address("10.0.0.1", 1, 1),
        ];
        foreach (SiloAddress target in targets[..3])
        {
            ledger.Seed(MembershipTestData.Row(target), MembershipTestData.Vote(target, 0, by));
        }

        ledger.Seed(MembershipTestData.Row(targets[3]), MembershipTestData.Vote(targets[3], 1, by), MembershipTestData.Vote(targets[3], 0, by));

        FogMembershipResult all = ledger.Apply(Request(ledger, FogMembershipOp.ReadAll), [], []);
        Assert.False(all.Changed);
        Assert.Equal(
            [("10.0.0.1", 1, 1, 0), ("10.0.0.1", 1, 1, 1), ("10.0.0.1", 1, 2, 0), ("10.0.0.1", 2, 1, 0), ("10.0.0.2", 1, 1, 0)],
            all.Votes.Select(vote => (vote.TargetIp, vote.TargetPort, vote.TargetGeneration, vote.Ordinal)));
    }

    [Fact]
    public void ReadingARowChangesNothing()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        SiloAddress address = MembershipTestData.Address(7103);
        FogMembershipRequest read = Request(ledger, FogMembershipOp.ReadRow, MembershipTestData.Row(address));
        FogMembershipResult missing = ledger.Apply(read, [], []);
        Assert.True(missing.Reply.Ok);
        Assert.False(missing.Changed);

        ledger.Seed(MembershipTestData.Row(address));
        FogMembershipResult found = ledger.Apply(read, [], []);
        Assert.Equal(1, found.Reply.RowCount);
        Assert.False(found.Changed);
    }

    [Theory]
    [InlineData(FogMembershipOp.ReadRow)]
    [InlineData(FogMembershipOp.Insert)]
    [InlineData(FogMembershipOp.Update)]
    [InlineData(FogMembershipOp.Alive)]
    public void ARequestMissingAnyPartOfItsAddressIsInvalid(FogMembershipOp op)
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        FogMembershipRow row = MembershipTestData.Row(MembershipTestData.Address(7104));
        FogMembershipRequest request = Request(ledger, op, row);
        Refused(ledger.Apply(request with { Ip = null }, [row], []), "invalid");
        Refused(ledger.Apply(request with { Port = null }, [row], []), "invalid");
        Refused(ledger.Apply(request with { Generation = null }, [row], []), "invalid");
    }

    [Theory]
    [InlineData(FogMembershipOp.Insert)]
    [InlineData(FogMembershipOp.Update)]
    [InlineData(FogMembershipOp.Alive)]
    public void AWriteMustCarryExactlyTheRowItNames(FogMembershipOp op)
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        SiloAddress address = MembershipTestData.Address("10.0.0.1", 7105, 4);
        FogMembershipRow row = MembershipTestData.Row(address);
        ledger.Seed(row);
        FogMembershipRequest request = Request(ledger, op, row) with { RowEtag = Assert.Single(ledger.Snapshot().Rows).RowEtag };

        Refused(ledger.Apply(request, [], []), "invalid");
        Refused(ledger.Apply(request, [row, row], []), "invalid");
        Refused(ledger.Apply(request, [row with { Port = 7106 }], []), "invalid");
        Refused(ledger.Apply(request, [row with { Ip = "10.0.0.2", Port = 7106 }], []), "invalid");
        Refused(ledger.Apply(request, [row with { Generation = 5 }], []), "invalid");
        Assert.Equal(1, ledger.Count);
    }

    [Fact]
    public void ACleanupNeedsACut()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        Refused(ledger.Apply(Request(ledger, FogMembershipOp.Cleanup), [], []), "invalid");
    }

    [Fact]
    public void ACleanupKeepsADeadRowWithAnySignOfLifeAtOrAfterTheCut()
    {
        DateTime start = MembershipTestData.Start;
        DateTime cut = start.AddMinutes(1);
        var ledger = new FogMembershipLedger(Service, Cluster);
        SiloAddress by = MembershipTestData.Address(7199);

        // Started before the cut but alive after it.
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7107), FogMemberStatus.Dead, start: start, alive: start.AddMinutes(2)));

        // Started and alive before the cut, but voted on after it as well as before.
        SiloAddress voted = MembershipTestData.Address(7108);
        ledger.Seed(
            MembershipTestData.Row(voted, FogMemberStatus.Dead, start: start, alive: start),
            MembershipTestData.Vote(voted, 0, by, start),
            MembershipTestData.Vote(voted, 1, by, start.AddMinutes(2)));

        // Last seen exactly at the cut.
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7109), FogMemberStatus.Dead, start: start, alive: cut));

        FogMembershipResult kept = ledger.Apply(Request(ledger, FogMembershipOp.Cleanup) with { BeforeTicks = FogMembershipTime.FormatTicks(cut.Ticks) }, [], []);
        Assert.True(kept.Reply.Ok);
        Assert.False(kept.Changed);
        Assert.Equal(3, ledger.Count);
    }

    [Fact]
    public void ASnapshotMayNotYetHaveHandedOutAnEtag()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        FogMembershipLedger again = FogMembershipLedger.FromSnapshot(ledger.Snapshot() with { Sequence = 0 });
        Assert.Equal(ledger.TableEtag, again.TableEtag);
    }

    [Fact]
    public void ALedgerFromASnapshotHoldsItsRows()
    {
        var ledger = new FogMembershipLedger(Service, Cluster);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7110)));
        FogMembershipLedger again = FogMembershipLedger.FromSnapshot(ledger.Snapshot());
        Assert.Equal(1, again.Count);
        Assert.Equal(ledger.Snapshot().Rows, again.Snapshot().Rows);
    }

    private static FogMembershipRequest Request(FogMembershipLedger ledger, FogMembershipOp op, FogMembershipRow? row = null) => new(
        op,
        Service,
        Cluster,
        ledger.Boot,
        false,
        row?.Ip,
        row?.Port,
        row?.Generation,
        ledger.Version + 1,
        ledger.TableEtag,
        null,
        null);

    private static void Refused(FogMembershipResult result, string error)
    {
        Assert.False(result.Reply.Ok);
        Assert.Equal(error, result.Reply.Error);
        Assert.False(result.Changed);
    }
}
