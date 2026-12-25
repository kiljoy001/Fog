namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// A membership table kept as slot files in a directory of its own, as the data node keeps it,
/// with the host's exclusive lock file. Fixture reads and seeds take the lock as a silo would.
/// </summary>
internal sealed class FileMembershipTableHost : IMembershipTableHost
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "fog-member-" + Guid.NewGuid().ToString("N"));

    public FileMembershipTableHost()
    {
        Slots = new FogMembershipDirectorySlots(directory);

        // The table is made for the cluster before any silo of another service can reach it.
        new FogMembershipStore(Slots).SaveAsync(new FogMembershipLedger(FakeMembershipControlHost.ServiceId, FakeMembershipControlHost.ClusterId).Snapshot()).GetAwaiter().GetResult();
    }

    public FogMembershipDirectorySlots Slots { get; }

    public string Directory => directory;

    public int Version => Load().Version;

    public string TableEtag => Load().TableEtag;

    public int Count => Load().Rows.Count;

    public IFogMembershipExecutor Executor(FogMembershipOptions options) => new FogMembershipFileExecutor(Slots, options);

    public void Seed(FogMembershipRow row, params FogMembershipVote[] votes)
    {
        var store = new FogMembershipStore(Slots);
        FogMembershipSnapshot snapshot = store.LoadAsync().GetAwaiter().GetResult() ?? throw new InvalidOperationException("Initialize the table first.");
        FogMembershipLedger ledger = FogMembershipLedger.FromSnapshot(snapshot);
        ledger.Seed(row, votes);
        store.SaveAsync(ledger.Snapshot()).GetAwaiter().GetResult();
    }

    public ValueTask DisposeAsync()
    {
        if (System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private FogMembershipSnapshot Load() =>
        new FogMembershipStore(Slots).LoadAsync().GetAwaiter().GetResult() ?? throw new InvalidOperationException("No table.");
}
