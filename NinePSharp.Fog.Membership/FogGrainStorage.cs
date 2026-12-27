using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Orleans.Runtime;
using Orleans.Storage;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// Grain state kept as files on the cluster's data node, so that a grain whose silo is lost finds
/// its state on the next. Each grain has a directory of its own, <c>{state}/{grain}</c>, holding
/// what the membership table's does: two slots written in turn, each sealed by a SHA-256 of its
/// bytes, and an exclusive lock. A write takes the lock, finds the record's number still the one
/// the grain read, which is its etag, and saves the next in the other slot; a second activation
/// left behind by a partition is refused rather than writing over the first. A read takes no
/// lock: it finds the last whole save.
/// </summary>
public sealed class FogGrainStorage : IGrainStorage
{
    internal const string Magic = "foggrain-v1";
    internal static readonly string[] SlotNames = ["state.0", "state.1"];

    private const int SealLength = 7 + 64 + 1;

    // Longer names than this are named by their digest: gefs takes no more in one element.
    private const int MaximumName = 200;

    private readonly ConcurrentDictionary<string, FogMembershipMountSlots> states = new(StringComparer.Ordinal);
    private readonly FogMembershipMountSlots root;
    private readonly TimeSpan deadline;
    private readonly TimeSpan retry;

    public FogGrainStorage(FogMembershipMountSlots root, TimeSpan? deadline = null, TimeSpan? retry = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        this.root = root;
        this.deadline = deadline ?? TimeSpan.FromSeconds(30);

        // Stryker disable once NullCoalescing : a retry of 50 ms in place of the one asked for only spaces the lock's tries apart
        this.retry = retry ?? TimeSpan.FromMilliseconds(50);
        if (this.deadline <= TimeSpan.Zero || this.retry <= TimeSpan.Zero)
        {
            throw new ArgumentException("Invalid grain storage lock timing.");
        }
    }

    /// <inheritdoc/>
    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        using var timeout = new CancellationTokenSource(deadline);
        Record? record = await LoadAsync(Slots(stateName, grainId), timeout.Token).ConfigureAwait(false);
        grainState.ETag = Etag(record)!;
        grainState.RecordExists = record is { State: not null };
        grainState.State = record is { State: { } state }
            ? JsonSerializer.Deserialize<T>(state)!
            : Activator.CreateInstance<T>();
    }

    /// <inheritdoc/>
    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        grainState.ETag = await SaveAsync(stateName, grainId, grainState.ETag, JsonSerializer.SerializeToUtf8Bytes(grainState.State)).ConfigureAwait(false);
        grainState.RecordExists = true;
    }

    /// <summary>Saves that the grain has no state: its number goes on, so an older etag stays refused.</summary>
    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        grainState.ETag = await SaveAsync(stateName, grainId, grainState.ETag, null).ConfigureAwait(false);
        grainState.RecordExists = false;
        grainState.State = Activator.CreateInstance<T>();
    }

    // A grain's name as one plain file name: letters, digits, '-', '_' and '.' stand for
    // themselves, but for a leading '.', and any other byte is written %xx.
    internal static string Name(string text)
    {
        var name = new StringBuilder();
        foreach (byte each in Encoding.UTF8.GetBytes(text))
        {
            char character = (char)each;
            bool plain = char.IsAsciiLetterOrDigit(character) || character is '-' or '_' || (character == '.' && name.Length > 0);
            name.Append(plain ? character.ToString() : "%" + each.ToString("x2", CultureInfo.InvariantCulture));
        }

        return name.Length <= MaximumName
            ? name.ToString()
            : "%sha256-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    internal static byte[] Encode(long writes, byte[]? state)
    {
        byte[] header = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{Magic} {writes} {(state is null ? "none" : "some")}\n"));
        byte[] body = [.. header, .. state ?? []];
        return [.. body, .. Encoding.ASCII.GetBytes("sha256 " + Convert.ToHexStringLower(SHA256.HashData(body)) + "\n")];
    }

    internal static Record? Decode(byte[] bytes)
    {
        int end = bytes.Length - SealLength;

        // Stryker disable once Equality : a seal over nothing has no fields and is refused below
        if (end < 0)
        {
            return null;
        }

        ReadOnlySpan<byte> body = bytes.AsSpan(0, end);
        if (Encoding.ASCII.GetString(bytes, end, SealLength) != "sha256 " + Convert.ToHexStringLower(SHA256.HashData(body)) + "\n")
        {
            return null;
        }

        int newline = body.IndexOf((byte)'\n');
        string[] fields = Encoding.ASCII.GetString(body[..Math.Max(newline, 0)]).Split(' ');
        if (fields.Length != 3 || fields[0] != Magic || fields[2] is not ("some" or "none") ||
            !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long writes))
        {
            return null;
        }

        return new Record(writes, fields[2] == "some" ? body[(newline + 1)..].ToArray() : null);
    }

    private static string? Etag(Record? record) => record?.Writes.ToString(CultureInfo.InvariantCulture);

    // The last whole save. A first save torn by a crash leaves one slot, broken, and the grain has
    // no state yet; with both slots there, one is always whole, and if neither is, the state is
    // damaged and the grain must not begin again as if it had none.
    private static async Task<Record?> LoadAsync(FogMembershipMountSlots slots, CancellationToken cancellationToken)
    {
        Record? best = null;
        int there = 0;
        foreach (string slot in SlotNames)
        {
            byte[]? bytes = await slots.ReadAsync(slot, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
            {
                continue;
            }

            there++;

            // Stryker disable once Equality : a save's number picks its slot, odd or even, so the two are never equal
            if (Decode(bytes) is { } record && (best is null || record.Writes > best.Writes))
            {
                best = record;
            }
        }

        return best is null && there == SlotNames.Length
            ? throw new IOException("Both slots of a grain's state are damaged.")
            : best;
    }

    private FogMembershipMountSlots Slots(string stateName, GrainId grainId) =>
        states.GetOrAdd(Name(stateName), root.Under).Under(Name(grainId.ToString()));

    private async Task<string> SaveAsync(string stateName, GrainId grainId, string? etag, byte[]? state)
    {
        FogMembershipMountSlots slots = Slots(stateName, grainId);
        using var timeout = new CancellationTokenSource(deadline);
        await using IAsyncDisposable held = await LockAsync(slots, timeout.Token).ConfigureAwait(false);
        Record? saved = await LoadAsync(slots, timeout.Token).ConfigureAwait(false);
        string? stored = Etag(saved);
        if (stored != etag)
        {
            throw new InconsistentStateException($"The state {stateName} of {grainId} has changed since it was read.", stored, etag);
        }

        long next = (saved?.Writes ?? 0) + 1;
        await slots.WriteAsync(SlotNames[next % 2], Encode(next, state), timeout.Token).ConfigureAwait(false);
        return next.ToString(CultureInfo.InvariantCulture);
    }

    private async Task<IAsyncDisposable> LockAsync(FogMembershipMountSlots slots, CancellationToken cancellationToken)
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

    internal sealed record Record(long Writes, byte[]? State);
}
