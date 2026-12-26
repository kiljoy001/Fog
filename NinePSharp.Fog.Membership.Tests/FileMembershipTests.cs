using System.Text;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

/// <summary>
/// The membership table kept as files: the sealed slots a torn or tampered write cannot pass
/// for a table, the ledger's own checks, the lock that makes a version a compare-and-swap
/// across silos, and the table on the data node's gefs over 9P.
/// </summary>
public sealed class FileMembershipTests
{
    private static readonly FogMembershipOptions Options = new(FakeMembershipControlHost.ServiceId, FakeMembershipControlHost.ClusterId, TimeSpan.FromSeconds(30));

    [Fact]
    public async Task ANewDirectoryHoldsNoTable()
    {
        await using var host = new EmptyDirectory();
        Assert.Null(await new FogMembershipStore(host.Slots).LoadAsync());
    }

    [Fact]
    public async Task SavesGoToEachSlotInTurnAndALoadTakesTheLast()
    {
        await using var host = new EmptyDirectory();
        var store = new FogMembershipStore(host.Slots);
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        await store.SaveAsync(ledger.Snapshot());
        Assert.True(File.Exists(Path.Combine(host.Path, "member.1")));
        Assert.False(File.Exists(Path.Combine(host.Path, "member.0")));

        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7001), FogMemberStatus.Active));
        await store.SaveAsync(ledger.Snapshot());
        Assert.True(File.Exists(Path.Combine(host.Path, "member.0")));
        Assert.Equal(2, store.Writes);

        var reader = new FogMembershipStore(host.Slots);
        FogMembershipSnapshot loaded = Assert.IsType<FogMembershipSnapshot>(await reader.LoadAsync());
        Assert.Single(loaded.Rows);
        Assert.Equal(2, reader.Writes);
        Assert.Equal(ledger.TableEtag, loaded.TableEtag);
    }

    [Fact]
    public async Task ASaveTornPartWayLeavesTheTableBefore()
    {
        await using var host = new EmptyDirectory();
        var store = new FogMembershipStore(host.Slots);
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        await store.SaveAsync(ledger.Snapshot());
        string before = ledger.TableEtag;
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7002), FogMemberStatus.Active));
        await store.SaveAsync(ledger.Snapshot());

        byte[] whole = await File.ReadAllBytesAsync(Path.Combine(host.Path, "member.0"));
        await File.WriteAllBytesAsync(Path.Combine(host.Path, "member.0"), whole[..(whole.Length / 2)]);

        FogMembershipSnapshot loaded = Assert.IsType<FogMembershipSnapshot>(await new FogMembershipStore(host.Slots).LoadAsync());
        Assert.Empty(loaded.Rows);
        Assert.Equal(before, loaded.TableEtag);
    }

    [Theory]
    [InlineData("fogmembertable-v1", "fogmembertable-v2")]
    [InlineData(" 1 ", " 9 ")]
    [InlineData("row_etag", "row_etaG")]
    public async Task ASlotChangedAfterItsSealIsNoTable(string from, string to)
    {
        await using var host = new EmptyDirectory();
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7003), FogMemberStatus.Active));
        await new FogMembershipStore(host.Slots).SaveAsync(ledger.Snapshot());
        string slot = Path.Combine(host.Path, "member.1");
        string text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(slot));
        Assert.Contains(from, text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(slot, ReplaceFirst(text, from, to));

        await AssertNoTableAsync(host);
    }

    [Theory]
    [InlineData("fogmembertable-v2 fog-test cluster-test 1 1 0 0 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 0 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test x 1 0 0 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 x 0 0 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 x 0 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 0 x 0\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 0 0 x\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 0 0 1\n")]
    [InlineData("fogmembertable-v1 fog-test cluster-test 1 1 0 0 0")]
    public async Task ASealedSlotWhoseHeaderIsWrongIsNoTable(string header)
    {
        await using var host = new EmptyDirectory();
        await File.WriteAllBytesAsync(Path.Combine(host.Path, "member.0"), Sealed(Encoding.ASCII.GetBytes(header)));
        await AssertNoTableAsync(host);
    }

    [Fact]
    public async Task ASealedSlotWhoseRecordsDoNotParseIsNoTable()
    {
        await using var host = new EmptyDirectory();
        byte[] body = Encoding.ASCII.GetBytes("fogmembertable-v1 fog-test cluster-test 1 1 3 0 0\nbad");
        await File.WriteAllBytesAsync(Path.Combine(host.Path, "member.0"), Sealed(body));
        await AssertNoTableAsync(host);
    }

    [Fact]
    public async Task ASlotWhoseRowCountDisagreesWithItsRowsIsNoTable()
    {
        await using var host = new EmptyDirectory();
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7004), FogMemberStatus.Active));
        FogMembershipSnapshot snapshot = ledger.Snapshot();
        byte[] meta = FogMembershipCodec.SerializeReply(new FogMembershipReply(FogMembershipOp.Init, snapshot.Boot, true, null, 0, snapshot.TableEtag, 2));
        byte[] rows = FogMembershipCodec.SerializeRows(snapshot.Rows);
        byte[] votes = FogMembershipCodec.SerializeVotes(snapshot.Votes);
        byte[] head = Encoding.ASCII.GetBytes($"fogmembertable-v1 fog-test cluster-test 1 {snapshot.Sequence} {meta.Length} {rows.Length} {votes.Length}\n");
        await File.WriteAllBytesAsync(Path.Combine(host.Path, "member.0"), Sealed([.. head, .. meta, .. rows, .. votes]));
        await AssertNoTableAsync(host);
    }

    [Fact]
    public void TheStoreRefusesNoSlotsAndEmptyBounds()
    {
        Assert.Throws<ArgumentNullException>(() => new FogMembershipStore(null!));
        var slots = new FogMembershipDirectorySlots(Path.GetTempPath());
        Assert.Throws<ArgumentOutOfRangeException>(() => new FogMembershipStore(slots, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FogMembershipStore(slots, 1, 0));
        Assert.Throws<ArgumentException>(() => new FogMembershipDirectorySlots(string.Empty));
    }

    [Fact]
    public void ALedgerNamesItsTablePlainly()
    {
        Assert.Throws<ArgumentException>(() => new FogMembershipLedger(string.Empty, "c"));
        Assert.Throws<ArgumentException>(() => new FogMembershipLedger("s", string.Empty));
        Assert.Throws<ArgumentException>(() => new FogMembershipLedger("s t", "c"));
        Assert.Throws<ArgumentException>(() => new FogMembershipLedger("s", "c\n"));
    }

    [Fact]
    public void ALedgerRestoresOnlyItsOwnTable()
    {
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        FogMembershipSnapshot before = ledger.Snapshot();
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7005), FogMemberStatus.Active));
        ledger.Restore(before);
        Assert.Equal(0, ledger.Count);
        Assert.Equal(before.TableEtag, ledger.TableEtag);

        Assert.Equal("cluster", Assert.Throws<FogException>(() => ledger.Restore(before with { ServiceId = "other" })).Message);
        Assert.Equal("cluster", Assert.Throws<FogException>(() => ledger.Restore(before with { ClusterId = "other" })).Message);
    }

    [Fact]
    public void ALedgerRefusesASnapshotThatIsNoTable()
    {
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        SiloAddress address = MembershipTestData.Address(7006);
        ledger.Seed(MembershipTestData.Row(address, FogMemberStatus.Active), MembershipTestData.Vote(address, 0, MembershipTestData.Address(7007)));
        FogMembershipSnapshot good = ledger.Snapshot();
        FogMembershipRow row = Assert.Single(good.Rows);

        void Refused(FogMembershipSnapshot snapshot) =>
            Assert.Equal("invalid-request", Assert.Throws<FogException>(() => FogMembershipLedger.FromSnapshot(snapshot)).Message);

        Refused(good with { Rows = [row, row] });
        Refused(good with { Rows = [row with { RowEtag = null }] });
        Refused(good with { Rows = [] });
        Refused(good with { Version = -1 });
        Refused(good with { Sequence = -1 });
        Refused(good with { TableEtag = string.Empty });

        // A refused restore leaves the table as it was.
        Assert.Throws<FogException>(() => ledger.Restore(good with { Version = -1 }));
        Assert.Equal(1, ledger.Count);
        Assert.Throws<ArgumentNullException>(() => FogMembershipLedger.FromSnapshot(null!));
        Assert.Throws<ArgumentNullException>(() => ledger.Restore(null!));
    }

    [Fact]
    public void ALedgerFromASnapshotGoesOnWithItsEtags()
    {
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7008), FogMemberStatus.Active));
        FogMembershipLedger again = FogMembershipLedger.FromSnapshot(ledger.Snapshot());
        Assert.Equal(ledger.Boot, again.Boot);
        Assert.Equal(ledger.Version, again.Version);
        Assert.Equal(ledger.TableEtag, again.TableEtag);

        // The next etag either hands out is the same: a reloaded table never reuses one already given.
        ledger.Seed(MembershipTestData.Row(MembershipTestData.Address(7009), FogMemberStatus.Active));
        again.Seed(MembershipTestData.Row(MembershipTestData.Address(7009), FogMemberStatus.Active));
        Assert.Equal(ledger.Snapshot().Rows.Select(row => row.RowEtag), again.Snapshot().Rows.Select(row => row.RowEtag));
    }

    [Fact]
    public void AnAliveThatIsNotLaterChangesNothing()
    {
        var ledger = new FogMembershipLedger(Options.ServiceId, Options.ClusterId);
        SiloAddress address = MembershipTestData.Address(7010);
        FogMembershipRow row = MembershipTestData.Row(address, FogMemberStatus.Active);
        ledger.Seed(row);
        FogMembershipRequest alive = new(
            FogMembershipOp.Alive, Options.ServiceId, Options.ClusterId, ledger.Boot, false, row.Ip, row.Port, row.Generation, null, null, null, null);
        Assert.False(ledger.Apply(alive, [row], []).Changed);
        FogMembershipResult later = ledger.Apply(alive, [row with { AliveTicks = FogMembershipTime.FormatTicks(FogMembershipTime.ParseTicks(row.AliveTicks) + 1) }], []);
        Assert.True(later.Changed);
        Assert.Equal(0, later.Reply.TableVersion);
        Assert.Throws<ArgumentNullException>(() => ledger.Apply(null!, [], []));
        Assert.Throws<ArgumentNullException>(() => ledger.Apply(alive, null!, []));
        Assert.Throws<ArgumentNullException>(() => ledger.Apply(alive, [], null!));
        Assert.Throws<ArgumentNullException>(() => ledger.Seed(null!));
    }

    [Fact]
    public async Task OnlyAnInitThatMayCreateMakesATable()
    {
        await using var host = new EmptyDirectory();
        var admissions = new FakeAdmissionList();
        var table = new FogMembershipTable(new FogMembershipFileExecutor(host.Slots, Options), admissions, Options);
        Assert.Equal("not-ready", (await Assert.ThrowsAsync<FogException>(() => table.InitializeMembershipTable(false))).Message);
        await table.InitializeMembershipTable(true);
        Assert.Equal(0, (await table.ReadAll()).Version.Version);

        await using var empty = new EmptyDirectory();
        var unmade = new FogMembershipFileExecutor(empty.Slots, Options);
        FogMembershipRequest read = new(FogMembershipOp.ReadAll, Options.ServiceId, Options.ClusterId, "boot", false, null, null, null, null, null, null, null);
        Assert.Equal("not-ready", (await Assert.ThrowsAsync<FogException>(() => unmade.ExecuteAsync(read, null, null, true, default))).Message);
        Assert.Null(await new FogMembershipStore(empty.Slots).LoadAsync());
    }

    [Fact]
    public async Task ReadsAndRefusalsWriteNoSlot()
    {
        await using var host = new EmptyDirectory();
        var executor = new FogMembershipFileExecutor(host.Slots, Options);
        var table = new FogMembershipTable(executor, new FakeAdmissionList(), Options);
        await table.InitializeMembershipTable(true);
        DateTime written = File.GetLastWriteTimeUtc(Path.Combine(host.Path, "member.1"));
        await table.ReadAll();
        await table.InitializeMembershipTable(true);
        Assert.False(File.Exists(Path.Combine(host.Path, "member.0")));
        Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(host.Path, "member.1")));
    }

    [Fact]
    public async Task TwoSilosOfferingTheSameVersionTogetherAreOneInsertAndOneConflict()
    {
        await using var host = new EmptyDirectory();
        var admissions = new FakeAdmissionList();
        var first = new FogMembershipTable(new FogMembershipFileExecutor(host.Slots, Options), admissions, Options);
        var second = new FogMembershipTable(new FogMembershipFileExecutor(new FogMembershipDirectorySlots(host.Path), Options), admissions, Options);
        await first.InitializeMembershipTable(true);
        await second.InitializeMembershipTable(true);

        for (int round = 0; round < 20; round++)
        {
            SiloAddress a = MembershipTestData.Address(8000 + (round * 2));
            SiloAddress b = MembershipTestData.Address(8001 + (round * 2));
            admissions.Admit(a, "did:a" + round);
            admissions.Admit(b, "did:b" + round);
            TableVersion version = MembershipTestData.Next((await first.ReadAll()).Version);
            bool[] won = await Task.WhenAll(
                Task.Run(() => first.InsertRow(MembershipTestData.Entry(a, SiloStatus.Joining), version)),
                Task.Run(() => second.InsertRow(MembershipTestData.Entry(b, SiloStatus.Joining), version)));
            Assert.Equal(1, won.Count(w => w));
            Assert.Equal(round + 1, (await second.ReadAll()).Version.Version);
        }

        Assert.Equal(20, (await first.ReadAll()).Members.Count);
    }

    [Fact]
    public async Task AnOperationWaitsForTheLockAndGivesUpAtItsDeadline()
    {
        await using var host = new EmptyDirectory();
        var executor = new FogMembershipFileExecutor(host.Slots, Options, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(10));
        var table = new FogMembershipTable(executor, new FakeAdmissionList(), Options);
        await table.InitializeMembershipTable(true);

        IAsyncDisposable held = Assert.IsAssignableFrom<IAsyncDisposable>(await host.Slots.TryLockAsync(default));
        Assert.Null(await host.Slots.TryLockAsync(default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => table.ReadAll());

        Task<MembershipTableData> waiting = Task.Run(() => table.ReadAll());
        await Task.Delay(50);
        Assert.False(waiting.IsCompleted);
        await held.DisposeAsync();
        Assert.Equal(0, (await waiting).Version.Version);
    }

    [Fact]
    public async Task TheFileExecutorRefusesNothingToRunOn()
    {
        var slots = new FogMembershipDirectorySlots(Path.GetTempPath());
        Assert.Throws<ArgumentNullException>(() => new FogMembershipFileExecutor(null!, Options));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipFileExecutor(slots, null!));
        Assert.Throws<ArgumentException>(() => new FogMembershipFileExecutor(slots, Options, TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new FogMembershipFileExecutor(slots, Options, null, TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new FogMembershipFileExecutor(slots, Options).ExecuteAsync(null!, null, null, false, default));
        Assert.Throws<ArgumentNullException>(() => new FogMembershipControlExecutor(null!, Options));
    }

    [Fact]
    public async Task TheTableLivesOnTheDataNodesGefs()
    {
        await using var node = new GefsDataNode();
        var admissions = new FakeAdmissionList();
        var first = new FogMembershipTable(new FogMembershipFileExecutor(await node.SlotsAsync(), Options), admissions, Options);
        var second = new FogMembershipTable(new FogMembershipFileExecutor(await node.SlotsAsync(), Options), admissions, Options);
        await first.InitializeMembershipTable(true);
        await second.InitializeMembershipTable(false);

        SiloAddress a = MembershipTestData.Address(9001);
        SiloAddress b = MembershipTestData.Address(9002);
        admissions.Admit(a, "did:a");
        admissions.Admit(b, "did:b");
        TableVersion version = MembershipTestData.Next((await first.ReadAll()).Version);
        bool[] won = await Task.WhenAll(
            first.InsertRow(MembershipTestData.Entry(a, SiloStatus.Joining), version),
            second.InsertRow(MembershipTestData.Entry(b, SiloStatus.Joining), version));
        Assert.Equal(1, won.Count(w => w));

        MembershipTableData seen = await second.ReadAll();
        Assert.Equal(1, seen.Version.Version);
        Assert.Single(seen.Members);

        node.Restart();
        var after = new FogMembershipTable(new FogMembershipFileExecutor(await node.SlotsAsync(), Options), admissions, Options);
        await after.InitializeMembershipTable(false);
        MembershipTableData kept = await after.ReadAll();
        Assert.Equal(seen.Version, kept.Version);
        Assert.Equal(seen.Members[0].Item2, kept.Members[0].Item2);
    }

    [Fact]
    public async Task ASiloThatDiesHoldingTheLockLetsItGo()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster");
        Stream? line = null;
        var dying = new FogMembershipMountSlots(await node.MountAsync(stream => line = stream), "/n/cluster");
        Assert.NotNull(await dying.TryLockAsync(default));
        Assert.Null(await slots.TryLockAsync(default));

        // Its connection drops; gefs clunks its fids, and the lock is free.
        Assert.IsAssignableFrom<Stream>(line).Dispose();
        IAsyncDisposable? freed = null;
        for (int tries = 0; tries < 100 && freed is null; tries++)
        {
            freed = await slots.TryLockAsync(default);
            if (freed is null)
            {
                await Task.Delay(20);
            }
        }

        await Assert.IsAssignableFrom<IAsyncDisposable>(freed).DisposeAsync();
    }

    [Fact]
    public async Task AShortWriteToTheDataNodeIsAnError()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(stream => new TappedStream(stream, shortWrite: true)), "/n/cluster");
        IOException error = await Assert.ThrowsAsync<IOException>(() => slots.WriteAsync("member.0", [1, 2, 3], default));
        Assert.Equal("Short write to the membership table.", error.Message);
    }

    [Fact]
    public async Task ADirectoryAnotherSiloMakesFirstIsUsedAsItIs()
    {
        await using var node = new GefsDataNode();
        var theirs = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster");
        int made = 0;
        void TheyAreFirst(byte type)
        {
            const byte Tcreate = 114;
            if (type == Tcreate && made++ == 0)
            {
                theirs.WriteAsync("member.0", [7], default).GetAwaiter().GetResult();
            }
        }

        // Their table is made after this silo has found no directory and before its own create arrives.
        var mine = new FogMembershipMountSlots(await node.MountAsync(stream => new TappedStream(stream, sending: TheyAreFirst)), "/n/cluster");
        await mine.WriteAsync("member.1", [8], default);
        Assert.Equal(2, made);
        Assert.Equal([7], await mine.ReadAsync("member.0", default));
        Assert.Equal([8], await theirs.ReadAsync("member.1", default));
    }

    [Fact]
    public async Task ASaveLooksForTheDirectoryOnlyWhenItIsMissing()
    {
        await using var node = new GefsDataNode();
        const byte Tstat = 124;
        int stats = 0;
        void Count(byte type) => stats += type == Tstat ? 1 : 0;
        var slots = new FogMembershipMountSlots(await node.MountAsync(stream => new TappedStream(stream, sending: Count)), "/n/cluster");
        await slots.WriteAsync("member.0", [1], default);
        Assert.NotEqual(0, stats);

        stats = 0;
        await slots.WriteAsync("member.0", [2], default);
        await slots.WriteAsync("member.1", [3], default);
        Assert.Equal(0, stats);
        Assert.Equal([2], await slots.ReadAsync("member.0", default));
    }

    [Fact]
    public async Task AMountThatAllowsNoCreateSaysSo()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(create: false), "/n/cluster");
        NinePSharp.Fog.Kernel.SyscallException error = await Assert.ThrowsAsync<NinePSharp.Fog.Kernel.SyscallException>(() => slots.WriteAsync("member.0", [1], default));
        Assert.StartsWith("mounted directory forbids creation", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADirectoryLockMakesItsDirectoryAndHonoursCancellation()
    {
        await using var host = new EmptyDirectory();
        var slots = new FogMembershipDirectorySlots(Path.Combine(host.Path, "not", "yet"));
        await using (IAsyncDisposable held = Assert.IsAssignableFrom<IAsyncDisposable>(await slots.TryLockAsync(default)))
        {
            Assert.True(File.Exists(Path.Combine(host.Path, "not", "yet", "member.lock")));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slots.TryLockAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void TheFileExecutorSaysWhatTimingItRefuses()
    {
        var slots = new FogMembershipDirectorySlots(Path.GetTempPath());
        ArgumentException refused = Assert.Throws<ArgumentException>(() => new FogMembershipFileExecutor(slots, Options, TimeSpan.Zero));
        Assert.Equal("Invalid membership lock timing.", refused.Message);
    }

    [Fact]
    public async Task ASiloThatMountsTheDataNodeMakesTheTablesFilesItself()
    {
        await using var node = new GefsDataNode();
        var mine = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster/member");
        var theirs = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster/member");

        Assert.Null(await mine.ReadAsync("member.0", default));
        await mine.WriteAsync("member.0", [1, 2, 3], default);
        Assert.Equal([1, 2, 3], await theirs.ReadAsync("member.0", default));
        await theirs.WriteAsync("member.0", [9], default);
        Assert.Equal([9], await mine.ReadAsync("member.0", default));

        // The lock is made held by whichever silo asks first; the other finds it busy until it is let go.
        IAsyncDisposable held = Assert.IsAssignableFrom<IAsyncDisposable>(await mine.TryLockAsync(default));
        Assert.Null(await theirs.TryLockAsync(default));
        await held.DisposeAsync();
        await held.DisposeAsync();
        await using (IAsyncDisposable again = Assert.IsAssignableFrom<IAsyncDisposable>(await theirs.TryLockAsync(default)))
        {
            Assert.Null(await mine.TryLockAsync(default));
        }
    }

    [Fact]
    public async Task ATableOnAMountedDataNodeStartsFromNothing()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster");
        var admissions = new FakeAdmissionList();
        var table = new FogMembershipTable(new FogMembershipFileExecutor(slots, Options), admissions, Options);
        await table.InitializeMembershipTable(true);
        MembershipTableData data = await table.ReadAll();
        Assert.Empty(data.Members);
        Assert.NotNull(await slots.ReadAsync("member.1", default));
    }

    [Fact]
    public async Task MountedSlotsCarryATableLargerThanOneMessage()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster");
        byte[] large = [.. Enumerable.Range(0, 20000).Select(index => (byte)(index * 7))];
        await slots.WriteAsync("member.1", large, default);
        Assert.Equal(large, await slots.ReadAsync("member.1", default));
        await slots.WriteAsync("member.1", [5], default);
        Assert.Equal([5], await slots.ReadAsync("member.1", default));
        await slots.WriteAsync("member.1", [], default);
        Assert.Empty(Assert.IsType<byte[]>(await slots.ReadAsync("member.1", default)));
    }

    [Fact]
    public async Task MountedSlotsRefuseWhatIsNotASlot()
    {
        await using var node = new GefsDataNode();
        var slots = new FogMembershipMountSlots(await node.MountAsync(), "/n/cluster");
        await Assert.ThrowsAsync<ArgumentNullException>(() => slots.WriteAsync("member.0", null!, default));
        foreach (string slot in new[] { "..", ".", "a/b" })
        {
            ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() => slots.ReadAsync(slot, default));
            Assert.StartsWith("A slot is a plain name in the table's directory.", refused.Message, StringComparison.Ordinal);
        }

        await Assert.ThrowsAnyAsync<ArgumentException>(() => slots.ReadAsync(string.Empty, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slots.ReadAsync("member.0", new CancellationToken(canceled: true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slots.TryLockAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task MountedSlotsTakePlainNames()
    {
        NinePSharp.Fog.Kernel.Process process = await NinePSharp.Fog.Kernel.FogKernel.InMemory(new Dictionary<string, NinePSharp.Fog.Kernel.ProgramMain>()).BootAsync();
        Assert.Throws<ArgumentNullException>(() => new FogMembershipMountSlots(null!, "/n"));
        ArgumentException rooted = Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, "n/data"));
        Assert.StartsWith("The table's directory is a rooted path of plain names.", rooted.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => new FogMembershipMountSlots(process, null!));
        Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, string.Empty));
        Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, "/n/./data"));
        Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, "/n/data/"));
        Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, "/n/../etc"));
        Assert.Throws<ArgumentException>(() => new FogMembershipMountSlots(process, "/n//data"));
        Assert.True(FogMembershipMountSlots.Busy("resource in use: '/n/data/member.lock'"));
        Assert.True(FogMembershipMountSlots.Busy("open/create -- file is locked: '/n/cluster/member.lock'"));
        Assert.False(FogMembershipMountSlots.Busy("permission denied"));
    }

    [Fact]
    public async Task ASlotTooShortToHoldASealIsNoTable()
    {
        await using var host = new EmptyDirectory();
        await File.WriteAllBytesAsync(Path.Combine(host.Path, "member.0"), new byte[60]);
        await AssertNoTableAsync(host);
    }

    [Fact]
    public async Task TheStoreSavesNoNullTable()
    {
        await using var host = new EmptyDirectory();
        await Assert.ThrowsAsync<ArgumentNullException>(() => new FogMembershipStore(host.Slots).SaveAsync(null!));
    }

    // Each slot that is there must fail to decode, not merely leave the load with nothing.
    private static async Task AssertNoTableAsync(EmptyDirectory host)
    {
        foreach (string slot in FogMembershipStore.SlotNames)
        {
            string path = Path.Combine(host.Path, slot);
            if (File.Exists(path))
            {
                Assert.False(FogMembershipStore.TryDecode(await File.ReadAllBytesAsync(path), FogMembershipCodec.DefaultMaximumBytes, FogMembershipCodec.DefaultMaximumRows, out FogMembershipSnapshot? snapshot, out long writes));
                Assert.Null(snapshot);
                Assert.Equal(0, writes);
            }
        }

        Assert.Null(await new FogMembershipStore(host.Slots).LoadAsync());
    }

    private static string ReplaceFirst(string text, string from, string to)
    {
        int at = text.IndexOf(from, StringComparison.Ordinal);
        return text[..at] + to + text[(at + from.Length)..];
    }

    private static byte[] Sealed(byte[] body) =>
        [.. body, .. Encoding.ASCII.GetBytes("sha256 " + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(body)) + "\n")];

    private sealed class EmptyDirectory : IAsyncDisposable
    {
        internal EmptyDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fog-member-" + Guid.NewGuid().ToString("N"));
            Slots = new FogMembershipDirectorySlots(Path);
            Directory.CreateDirectory(Path);
        }

        internal string Path { get; }

        internal FogMembershipDirectorySlots Slots { get; }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}
