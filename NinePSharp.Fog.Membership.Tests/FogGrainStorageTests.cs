using System.Security.Cryptography;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

/// <summary>Grain state as files on the data node, through the kernel mounts of the silos that share it.</summary>
public sealed class FogGrainStorageTests
{
    private const string Kind = "fog-process";
    private static readonly GrainId Id = GrainId.Create("process", "7");

    [Fact]
    public async Task AStateSavedByOneSiloIsReadByAnother()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage first = await StorageAsync(node);
        FogGrainStorage second = await StorageAsync(node);
        var none = new GrainState<Counter>(new Counter { Value = 9 }) { ETag = "9", RecordExists = true };
        await first.ReadStateAsync(Kind, Id, none);
        Assert.Equal((0, null, false), (none.State.Value, none.ETag, none.RecordExists));

        for (int value = 1; value <= 3; value++)
        {
            none.State.Value = value * 10;
            await first.WriteStateAsync(Kind, Id, none);
            Assert.Equal((value.ToString(), true), (none.ETag, none.RecordExists));
            Assert.Equal((value * 10, value.ToString(), true), Seen(await ReadAsync(second)));
        }

        node.Restart();
        Assert.Equal((30, "3", true), Seen(await ReadAsync(await StorageAsync(node))));
    }

    [Fact]
    public async Task StatesAreKeptApartByNameAndByGrain()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node);
        GrainId other = GrainId.Create("process", "8");
        await storage.WriteStateAsync(Kind, Id, State(1));
        await storage.WriteStateAsync(Kind, other, State(2));
        await storage.WriteStateAsync("fog-root", Id, State(3));
        Assert.Equal(1, (await ReadAsync(storage)).State.Value);
        Assert.Equal(2, (await ReadAsync(storage, id: other)).State.Value);
        Assert.Equal(3, (await ReadAsync(storage, "fog-root")).State.Value);
    }

    [Fact]
    public async Task AWriteFromAnActivationLeftBehindIsRefused()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node);
        GrainState<Counter> current = State(1);
        await storage.WriteStateAsync(Kind, Id, current);
        GrainState<Counter> behind = await ReadAsync(storage);
        current.State.Value = 2;
        await storage.WriteStateAsync(Kind, Id, current);

        behind.State.Value = 50;
        InconsistentStateException refused = await Assert.ThrowsAsync<InconsistentStateException>(() => storage.WriteStateAsync(Kind, Id, behind));
        Assert.Equal(("2", "1"), (refused.StoredEtag, refused.CurrentEtag));
        Assert.Contains($"The state {Kind} of {Id} has changed since it was read.", refused.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InconsistentStateException>(() => storage.ClearStateAsync(Kind, Id, behind));
        await Assert.ThrowsAsync<InconsistentStateException>(() => storage.WriteStateAsync(Kind, Id, State(60)));
        Assert.Equal((2, "2", true), Seen(await ReadAsync(storage)));
    }

    [Fact]
    public async Task AClearedStateIsGoneAndItsOldEtagStaysRefused()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node);
        GrainState<Counter> state = State(5);
        await storage.WriteStateAsync(Kind, Id, state);
        GrainState<Counter> behind = await ReadAsync(storage);
        await storage.ClearStateAsync(Kind, Id, state);
        Assert.Equal((0, "2", false), Seen(state));
        Assert.Equal((0, "2", false), Seen(await ReadAsync(storage)));
        await Assert.ThrowsAsync<InconsistentStateException>(() => storage.WriteStateAsync(Kind, Id, behind));

        state.State.Value = 6;
        await storage.WriteStateAsync(Kind, Id, state);
        Assert.Equal((6, "3", true), Seen(await ReadAsync(storage)));
    }

    [Fact]
    public async Task ATornSaveLeavesTheOneBeforeIt()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node);
        FogMembershipMountSlots files = await FilesAsync(node);
        GrainState<Counter> state = State(1);
        await storage.WriteStateAsync(Kind, Id, state);
        state.State.Value = 2;
        await storage.WriteStateAsync(Kind, Id, state);
        byte[] whole = (await files.ReadAsync("state.0", default))!;
        await files.WriteAsync("state.0", whole[..^9], default);
        Assert.Equal((1, "1", true), Seen(await ReadAsync(storage)));

        // Not a torn save now but a lost state: it must not be taken for a grain that has none.
        await files.WriteAsync("state.1", [1, 2, 3], default);
        IOException lost = await Assert.ThrowsAsync<IOException>(() => ReadAsync(storage));
        Assert.Equal("Both slots of a grain's state are damaged.", lost.Message);
    }

    [Fact]
    public async Task ATornFirstSaveLeavesNoState()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node);
        await (await FilesAsync(node)).WriteAsync("state.1", Encoding.ASCII.GetBytes("foggrain"), default);
        Assert.Equal((0, null, false), Seen(await ReadAsync(storage)));
        await storage.WriteStateAsync(Kind, Id, State(4));
        Assert.Equal((4, "1", true), Seen(await ReadAsync(storage)));
    }

    [Fact]
    public async Task ASaveWaitsForTheGrainsLockAndGivesUpAtItsDeadline()
    {
        await using var node = new GefsDataNode();
        FogGrainStorage storage = await StorageAsync(node, TimeSpan.FromMilliseconds(400));
        IAsyncDisposable? held = await (await FilesAsync(node)).TryLockAsync(default);
        Assert.NotNull(held);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.WriteStateAsync(Kind, Id, State(1)).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Null((await ReadAsync(storage)).ETag);

        FogGrainStorage patient = await StorageAsync(node);
        Task saving = patient.WriteStateAsync(Kind, Id, State(2));
        await Task.Delay(200);
        Assert.False(saving.IsCompleted);
        await held.DisposeAsync();
        await saving.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(2, (await ReadAsync(storage)).State.Value);

        // The save let its lock go.
        await using IAsyncDisposable? again = await (await FilesAsync(node)).TryLockAsync(default);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task ALockAndSlotsBelowAreOfTheirOwnDirectory()
    {
        await using var node = new GefsDataNode();
        FogMembershipMountSlots table = await node.SlotsAsync();
        FogMembershipMountSlots below = table.Under("a");
        await below.WriteAsync("s", [1], default);
        Assert.Null(await table.ReadAsync("s", default));
        Assert.Equal([1], await (await node.SlotsAsync()).Under("a").ReadAsync("s", default));
        await using IAsyncDisposable? one = await table.TryLockAsync(default);
        await using IAsyncDisposable? two = await below.TryLockAsync(default);
        Assert.True(one is not null && two is not null);
        Assert.Throws<ArgumentException>(() => table.Under("a/b"));
        Assert.Throws<ArgumentException>(() => table.Under(".."));
    }

    [Theory]
    [InlineData("fog-process", "fog-process")]
    [InlineData("process/7", "process%2f7")]
    [InlineData("A_z.9", "A_z.9")]
    [InlineData("..", "%2e.")]
    [InlineData("100%", "100%25")]
    [InlineData("é", "%c3%a9")]
    public void AGrainsNameIsOnePlainFileName(string text, string name) => Assert.Equal(name, FogGrainStorage.Name(text));

    [Fact]
    public void ALongNameIsItsDigest()
    {
        Assert.Equal(new string('a', 200), FogGrainStorage.Name(new string('a', 200)));
        string text = new('a', 201);
        Assert.Equal("%sha256-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), FogGrainStorage.Name(text));
    }

    [Fact]
    public void ARecordIsReadOnlyWhole()
    {
        byte[] some = FogGrainStorage.Encode(12, [0, 10, 255]);
        Assert.StartsWith("foggrain-v1 12 some\n", Encoding.Latin1.GetString(some), StringComparison.Ordinal);
        FogGrainStorage.Record record = FogGrainStorage.Decode(some)!;
        Assert.Equal(12, record.Writes);
        Assert.Equal([0, 10, 255], record.State);
        Assert.Equal([], FogGrainStorage.Decode(FogGrainStorage.Encode(1, []))!.State);
        FogGrainStorage.Record none = FogGrainStorage.Decode(FogGrainStorage.Encode(13, null))!;
        Assert.Equal((13, null), (none.Writes, none.State));

        for (int length = 0; length < some.Length; length++)
        {
            Assert.Null(FogGrainStorage.Decode(some[..length]));
        }

        for (int at = 0; at < some.Length; at++)
        {
            byte[] changed = [.. some];
            changed[at] ^= 1;
            Assert.Null(FogGrainStorage.Decode(changed));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("foggrain-v1 1 some")]
    [InlineData("foggrain-v1 1\n")]
    [InlineData("foggrain-v1 1 some more\n")]
    [InlineData("foggrain-v2 1 some\n")]
    [InlineData("foggrain-v1 -1 some\n")]
    [InlineData("foggrain-v1 1 many\n")]
    public void ASealedRecordWithAnotherHeaderIsRefused(string body)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(body);
        string seal = "sha256 " + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\n";
        Assert.Null(FogGrainStorage.Decode([.. bytes, .. Encoding.ASCII.GetBytes(seal)]));
    }

    [Fact]
    public async Task ItsArgumentsAreChecked()
    {
        await using var node = new GefsDataNode();
        FogMembershipMountSlots slots = await node.SlotsAsync();
        Assert.Throws<ArgumentNullException>(() => new FogGrainStorage(null!));
        foreach ((int deadline, int retry) in new[] { (0, 1), (1, 0) })
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() => new FogGrainStorage(slots, TimeSpan.FromSeconds(deadline), TimeSpan.FromSeconds(retry)));
            Assert.Equal("Invalid grain storage lock timing.", refused.Message);
        }

        var storage = new FogGrainStorage(slots);
        Assert.Equal("grainState", (await Assert.ThrowsAsync<ArgumentNullException>(() => storage.ReadStateAsync<Counter>(Kind, Id, null!))).ParamName);
        Assert.Equal("grainState", (await Assert.ThrowsAsync<ArgumentNullException>(() => storage.WriteStateAsync<Counter>(Kind, Id, null!))).ParamName);
        Assert.Equal("grainState", (await Assert.ThrowsAsync<ArgumentNullException>(() => storage.ClearStateAsync<Counter>(Kind, Id, null!))).ParamName);
        await storage.WriteStateAsync(Kind, Id, State(1));
        Assert.Equal(1, (await ReadAsync(storage)).State.Value);
    }

    private static async Task<FogGrainStorage> StorageAsync(GefsDataNode node, TimeSpan? deadline = null) =>
        new((await node.SlotsAsync()).Under("grains"), deadline, TimeSpan.FromMilliseconds(20));

    private static async Task<FogMembershipMountSlots> FilesAsync(GefsDataNode node) =>
        (await node.SlotsAsync()).Under("grains").Under(Kind).Under("process%2f7");

    private static async Task<GrainState<Counter>> ReadAsync(FogGrainStorage storage, string kind = Kind, GrainId? id = null)
    {
        var state = new GrainState<Counter>();
        await storage.ReadStateAsync(kind, id ?? Id, state);
        return state;
    }

    private static GrainState<Counter> State(int value) => new(new Counter { Value = value });

    private static (int Value, string? Etag, bool Exists) Seen(GrainState<Counter> state) => (state.State.Value, state.ETag, state.RecordExists);

    private sealed class Counter
    {
        public int Value { get; set; }
    }
}
