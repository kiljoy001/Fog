using NinePSharp.Fog.Server;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The cluster's table kept as a file of the data node's gefs (or of a host directory): each
/// operation holds the table's exclusive lock file, loads the last whole save, applies the request
/// as the control host would, and saves the table again when it changed, before the lock is let
/// go. The lock is what makes a table version and etag a compare-and-swap across silos: no other
/// silo reads or writes the table between this operation's check and its save. A lock that is
/// busy is tried again until the deadline. Only an Init that may create the table makes one where
/// none is, for the service and cluster the silo names; any other operation then is not ready.
/// </summary>
public sealed class FogMembershipFileExecutor : IFogMembershipExecutor
{
    private readonly IFogMembershipLockedSlots slots;
    private readonly FogMembershipStore store;
    private readonly FogMembershipOptions options;
    private readonly TimeSpan deadline;
    private readonly TimeSpan retry;

    public FogMembershipFileExecutor(IFogMembershipLockedSlots slots, FogMembershipOptions options, TimeSpan? deadline = null, TimeSpan? retry = null)
    {
        // Stryker disable once Statement : the store refuses a null slots with the same ArgumentNullException
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(options);
        this.slots = slots;
        this.options = options;
        store = new FogMembershipStore(slots, options.MaximumBytes, options.MaximumRows);
        this.deadline = deadline ?? TimeSpan.FromSeconds(30);

        // Stryker disable once NullCoalescing : a retry of 50 ms in place of the one asked for only spaces the lock's tries apart
        this.retry = retry ?? TimeSpan.FromMilliseconds(50);
        if (this.deadline <= TimeSpan.Zero || this.retry <= TimeSpan.Zero)
        {
            throw new ArgumentException("Invalid membership lock timing.");
        }
    }

    public async Task<FogMembershipResult> ExecuteAsync(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow>? entry,
        IReadOnlyList<FogMembershipVote>? votes,
        bool read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(deadline);
        await using IAsyncDisposable held = await LockAsync(timeout.Token).ConfigureAwait(false);
        FogMembershipSnapshot? saved = await store.LoadAsync(timeout.Token).ConfigureAwait(false);
        FogMembershipLedger ledger;
        if (saved is not null)
        {
            ledger = FogMembershipLedger.FromSnapshot(saved);
        }
        else if (request.Op == FogMembershipOp.Init && request.TryInit)
        {
            ledger = new FogMembershipLedger(options.ServiceId, options.ClusterId);
            await store.SaveAsync(ledger.Snapshot(), timeout.Token).ConfigureAwait(false);
        }
        else
        {
            throw new FogException("not-ready");
        }

        FogMembershipResult result = ledger.Apply(request, entry ?? [], votes ?? []);
        if (result.Changed)
        {
            await store.SaveAsync(ledger.Snapshot(), timeout.Token).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<IAsyncDisposable> LockAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            IAsyncDisposable? held = await slots.TryLockAsync(cancellationToken).ConfigureAwait(false);
            if (held is not null)
            {
                return held;
            }

            await Task.Delay(retry, cancellationToken).ConfigureAwait(false);
        }
    }
}
